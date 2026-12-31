using Microsoft.Data.Sqlite;
using Syno.TinyTorrent.Shared;
using Syno.TinyTorrent.Shared.Network;
using Syno.TinyTorrent.Shared.Storage;
using Syno.TinyTorrent.Subtitles.Suppliers;
using SupplierType = Syno.TinyTorrent.Subtitles.Supplier;

namespace Syno.TinyTorrent.Subtitles;

internal sealed partial class Acquisition(
    Database database,
    ProviderHttp http,
    RequestPolicy policy
) : IAsyncDisposable
{
    internal required BackgroundWork Work { get; init; }

    /// <summary>
    /// The directory of the exception log, which receives the failures of the
    /// background work that nobody expected.
    /// </summary>
    internal string? LogDirectory { get; init; }
    internal const int MaximumExtras = 3;

    private readonly SemaphoreSlim _operation = new(1);
    // The operations that wait for _operation through TakeForPerson. The
    // worker's step gives way to them before its next search request.
    private int _personWaiting;
    private readonly CancellationTokenSource _lifetime = new();
    private Task _saves = Task.CompletedTask;
    private bool _reconcileAfterSave;
    private readonly object _requestSync = new();
    private Requests _requests = new(new CancellationTokenSource());
    private Task? _worker;
    private string _language = "en";
    private bool _connected;
    private volatile bool _closing;
    private bool _disposed;
    private Account _account = new Account.BuiltIn(SubtitleSupplier.OpenSubtitles);
    private Allowance _allowance = new();
    private Account? _checkedAccount;
    internal IReadOnlyList<Supplier> Suppliers { get; } = SupplierType.CreateAll(policy);
    internal Supplier? Supplier => GetSupplier(SupplierId);

    internal Supplier? GetSupplier(SubtitleSupplier supplierId) =>
        Suppliers.FirstOrDefault(supplier => supplier.SupplierId == supplierId);

    private Supplier RequireSupplier(SubtitleSupplier supplierId) =>
        GetSupplier(supplierId) ?? throw new SubtitleException(SubtitleFailure.Unavailable);

    internal bool IsDisposed => _disposed;
    internal bool Enabled { get; private set; }
    internal SubtitleSupplier SupplierId => _account.SupplierId;
    internal string[] Languages { get; private set; } = [];

    // Automatic searches keep the saved number of alternatives independently of Find.
    internal int Extras { get; private set; } = 1;
    internal IReadOnlyList<string> EffectiveLanguages =>
        Languages.Length == 0 ? [_language] : Languages;
    internal bool Ready =>
        Supplier is { } supplier
        && supplier.Configured(_account)
        && EffectiveLanguages.Any(supplier.Supports);
    internal bool CanCheck => Supplier?.Configured(_account) == true;

    // Failure derives from the database health, the saved configuration, the
    // supplier's last answers about access and reach, the allowance and the
    // file health, so each fact has one writer.
    private AccountCheck _check;
    private SupplierReach _reach;
    private SqliteException? _databaseFailure;
    private bool _saveFailed;
    // Several jobs can try the same vacant rank when earlier files already exist.
    private readonly Dictionary<string, string> _failedSaves = new(StringComparer.OrdinalIgnoreCase);
    internal SqliteException? DatabaseFailure => _databaseFailure;
    internal SubtitleFailure Failure =>
        _databaseFailure is not null ? SubtitleFailure.Database
        : Supplier is not { Available: true } ? SubtitleFailure.Unavailable
        : !Ready ? SubtitleFailure.Unconfigured
        : _check == AccountCheck.Refused ? SubtitleFailure.Authentication
        : _reach == SupplierReach.Network ? SubtitleFailure.Network
        : _reach == SupplierReach.Route ? SubtitleFailure.Route
        : RetryAt > DateTimeOffset.UtcNow ? SubtitleFailure.Quota
        : _saveFailed ? SubtitleFailure.Save
        : SubtitleFailure.None;
    internal bool Checked => _check == AccountCheck.Verified;
    internal DateTimeOffset? RetryAt => _allowance.RetryAt;

    internal int WithSubtitles { get; private set; }
    internal int? Found { get; private set; }

    // The movies Find accepted, counted when it starts, because the worker
    // changes the batch while the page reads the total.
    internal int FindTotal { get; private set; }
    internal long BatchId { get; private set; }

    // Manual work is unfinished: a batch, or manual jobs kept from an earlier
    // session.
    internal bool Finding { get; private set; }
    internal int Blocked { get; private set; }
    internal event EventHandler? Changed;
    internal event EventHandler? LanguagesChanged;

    // Raised on a worker thread. Automatic retries of the same failed save
    // keep the message bar but do not repeat the file notification.
    internal event EventHandler<FileFailure>? FileFailed;

    internal void ResetSaveWarnings()
    {
        lock (_requestSync)
            _failedSaves.Clear();
    }

    // Whether a save that failed still waits; an automatic retry clears
    // Failure until the save fails again.
    internal bool HasFailedSaves
    {
        get
        {
            lock (_requestSync)
                return _failedSaves.Count > 0;
        }
    }

    internal async Task Initialize(string language)
    {
        Invalidate();
        await _operation.WaitAsync(_lifetime.Token).ConfigureAwait(false);
        try
        {
            await policy.Initialize(_lifetime.Token).ConfigureAwait(false);
            _language = language;
            _check = AccountCheck.Unchecked;
            _reach = SupplierReach.Ok;
            _saveFailed = false;
            ResetSaveWarnings();
            _checkedAccount = null;
            _batch.Clear();
            Found = null;
            await Load().ConfigureAwait(false);
            await RefreshCounts().ConfigureAwait(false);
            _databaseFailure = null;
            _worker ??= Task.Run(Pump);
        }
        finally
        {
            _operation.Release();
            Notify();
        }
    }

    internal void SetConnected(bool connected)
    {
        if (_disposed || _connected == connected)
            return;
        _connected = connected;
        Invalidate();
        if (connected)
            Wake();
    }

    internal async Task SetLanguage(string language)
    {
        if (_language == language)
            return;
        _language = language;
        if (Languages.Length == 0)
            await SetLanguages([]).ConfigureAwait(false);
        else
            Notify();
    }

    // Called while acquisition is suspended; admission rechecks remote waits.
    internal void ChangeRoute(SqliteConnection connection)
    {
        MakeDue(connection, SubtitleOutcome.Pending);
        // A new route needs a new check, but a refusal belongs to the account.
        if (_check == AccountCheck.Verified)
            _check = AccountCheck.Unchecked;
        _checkedAccount = null;
        _reach = SupplierReach.Ok;
    }

    internal async Task Suspend(Func<Task> apply)
    {
        Invalidate();
        await _operation.WaitAsync(_lifetime.Token).ConfigureAwait(false);
        try
        {
            await apply().ConfigureAwait(false);
            await RefreshAllowance().ConfigureAwait(false);
            if (_reach == SupplierReach.Network)
                _reach = SupplierReach.Ok;
            await RefreshCounts().ConfigureAwait(false);
        }
        finally
        {
            _operation.Release();
            Notify();
            Wake();
            // Invalidate ended a reconciliation that was running, so its movies
            // get their searches from this one. The caller waits for the change
            // alone, not for the folders a reconciliation inspects.
            _ = ReconcileInBackground();
        }
    }

    internal void ResetProtection(SqliteConnection connection, string? providerId)
    {
        Execute(
            connection,
            """
            UPDATE subtitle_searches SET reusable=0
            WHERE ($provider IS NULL OR provider_id=$provider)
                AND (rejected=1 OR EXISTS(SELECT 1 FROM request_blocks b
                    WHERE b.provider_id=subtitle_searches.provider_id AND b.question_id=subtitle_searches.question_id));
            """,
            ("$provider", providerId)
        );
        // A saved supplier this version does not know matches no provider.
        if (providerId is not null && providerId != Supplier?.ProviderId)
            return;
        MakeDue(connection, SubtitleOutcome.Blocked);
        MakeDue(connection, SubtitleOutcome.Pending);
    }

    // Completes when every settings write queued so far has been applied or
    // has failed. Until then a view keeps the person's choices instead of
    // showing the saved values.
    internal Task Saving => _saves;

    // Applies settings writes one at a time in the order the person made them,
    // whichever view made them. Callers are on the UI thread, and
    // DisposeAsync applies every queued write before the lifetime ends.
    private Task Queue(Func<Task> write)
    {
        Task previous;
        // Completes before the returned task, so a caller that resumes after
        // its write sees Saving finished when nothing else is queued.
        var written = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_requestSync)
        {
            if (_closing)
                return Task.FromCanceled(new CancellationToken(true));
            previous = _saves;
            _saves = written.Task;
        }
        return Write();

        async Task Write()
        {
            try
            {
                await previous.ConfigureAwait(false);
                await write().ConfigureAwait(false);
            }
            finally
            {
                // A later write, even one that fails or only changes Extras,
                // inherits any reconciliation owed by earlier writes.
                lock (_requestSync)
                {
                    if (_saves == written.Task && _reconcileAfterSave)
                    {
                        _reconcileAfterSave = false;
                        _ = ReconcileInBackground();
                    }
                    written.SetResult();
                }
                // A view that waits for Saving shows the saved values when
                // the last queued write raises Changed.
                Notify();
            }
        }
    }

    // Saves a configuration change that changes jobs, alone under the
    // operation gate and ahead of the worker. The counts are read again before
    // other work continues. Queue leaves the folder scan to the last write.
    private async Task Reconfigure(Func<Task> save)
    {
        await TakeForPerson(_lifetime.Token).ConfigureAwait(false);
        try
        {
            await save().ConfigureAwait(false);
            _reconcileAfterSave = true;
            await RefreshCounts().ConfigureAwait(false);
        }
        finally
        {
            _operation.Release();
        }
    }

    internal Task SetEnabled(bool enabled) => Queue(() => WriteEnabled(enabled));

    private async Task WriteEnabled(bool enabled)
    {
        Invalidate(settingsChanged: true);
        await Reconfigure(async () =>
            {
                await Run(
                        connection =>
                        {
                            Execute(
                                connection,
                                "UPDATE subtitle_settings SET enabled=$value WHERE singleton=1;",
                                ("$value", enabled)
                            );
                            if (!enabled)
                                CancelAutomatic(connection);
                            return true;
                        },
                        _lifetime.Token
                    )
                    .ConfigureAwait(false);
                Enabled = enabled;
            })
            .ConfigureAwait(false);
    }

    internal Task SetLanguages(IEnumerable<string> languages) =>
        Queue(() => WriteLanguages(languages));

    // Follows the interface language, or keeps the languages in effect when
    // the write runs.
    internal Task FollowLanguage(bool follows) =>
        Queue(() => WriteLanguages(follows ? [] : EffectiveLanguages));

    // Adds and removes languages from the ones in effect when the write runs.
    // An empty result would follow the interface language, which only
    // FollowLanguage chooses.
    internal Task ChangeLanguages(string[] added, string[] removed) =>
        Queue(async () =>
        {
            var wanted = EffectiveLanguages
                .Where(tag => !removed.Contains(tag, StringComparer.OrdinalIgnoreCase))
                .Concat(added)
                .ToArray();
            if (wanted.Length > 0)
                await WriteLanguages(wanted).ConfigureAwait(false);
        });

    private async Task WriteLanguages(IEnumerable<string> languages)
    {
        var values = languages.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (
            values.Any(value =>
                !EffectiveLanguages.Contains(value, StringComparer.OrdinalIgnoreCase)
                && Supplier?.Supports(value) != true
            )
        )
            throw new SubtitleException(SubtitleFailure.Unconfigured);
        Invalidate(settingsChanged: true);
        await Reconfigure(async () =>
            {
                await Run(
                        connection =>
                        {
                            Execute(
                                connection,
                                "UPDATE subtitle_settings SET languages=$value WHERE singleton=1;",
                                ("$value", System.Text.Json.JsonSerializer.Serialize(values))
                            );
                            CancelLanguages(connection, values.Length == 0 ? [_language] : values);
                            return true;
                        },
                        _lifetime.Token
                    )
                    .ConfigureAwait(false);
                Languages = values;
            })
            .ConfigureAwait(false);
    }

    internal Task SetExtras(int extras) => Queue(() => WriteExtras(extras));

    private async Task WriteExtras(int extras)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(extras);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(extras, MaximumExtras);
        await TakeForPerson(_lifetime.Token).ConfigureAwait(false);
        try
        {
            await Run(
                    connection =>
                    {
                        Execute(
                            connection,
                            "UPDATE subtitle_settings SET extras=$value WHERE singleton=1;",
                            ("$value", extras)
                        );
                        return true;
                    },
                    _lifetime.Token
                )
                .ConfigureAwait(false);
            Extras = extras;
        }
        finally
        {
            _operation.Release();
            Notify();
        }
    }

    // Find's counts depend on the shared search limit.
    internal void RefreshLookupLimit() => Notify();

    // Another supplier starts with an empty account, so the saved supplier's
    // credentials are never sent to it.
    internal Draft Edit(SubtitleSupplier supplierId)
    {
        AccountInput input =
            supplierId != SupplierId ? new AccountInput.BuiltIn()
            : _account switch
            {
                Account.OwnKey => new AccountInput.OwnKey(new Secret.Kept()),
                Account.SignedIn signedIn => new AccountInput.SignedIn(
                    signedIn.Username,
                    new Secret.Kept()
                ),
                Account.PasswordNeeded needed => new AccountInput.SignedIn(needed.Username, null),
                _ => new AccountInput.BuiltIn(),
            };
        return new(supplierId, input);
    }

    // The one place that reads a kept secret. A kept password belongs to the
    // saved user name, so another user name needs a typed password.
    private Account Interpret(Draft draft)
    {
        var saved = draft.SupplierId == SupplierId ? _account : null;
        Account account = draft.Input switch
        {
            AccountInput.BuiltIn => new Account.BuiltIn(draft.SupplierId),
            AccountInput.OwnKey { Key: Secret.Typed typed } => new Account.OwnKey(
                draft.SupplierId,
                typed.Value
            ),
            AccountInput.OwnKey { Key: Secret.Kept } when saved is Account.OwnKey kept => kept,
            AccountInput.SignedIn { Password: Secret.Typed typed } signedIn =>
                new Account.SignedIn(draft.SupplierId, signedIn.Username, typed.Value),
            AccountInput.SignedIn { Password: Secret.Kept } signedIn
                when saved is Account.SignedIn kept && kept.Username == signedIn.Username => kept,
            _ => throw new SubtitleException(SubtitleFailure.Unconfigured),
        };
        return RequireSupplier(draft.SupplierId).Accepts(account)
            ? account
            : throw new SubtitleException(SubtitleFailure.Unconfigured);
    }

    // Choosing the saved supplier again keeps its account.
    internal Task SelectSupplier(SubtitleSupplier supplierId) =>
        Queue(() =>
            supplierId == SupplierId
                ? Task.CompletedTask
                : SaveAccount(new Account.BuiltIn(supplierId))
        );

    internal Task Save(Draft draft) => Queue(() => SaveAccount(Interpret(draft)));

    private async Task SaveAccount(Account account)
    {
        var changed = account != _account;
        if (changed)
            Invalidate(settingsChanged: true);
        var username = account is Account.SignedIn signedIn ? signedIn.Username : string.Empty;
        var secret = account switch
        {
            Account.OwnKey own => Credentials.Protect(own.Key),
            Account.SignedIn user => Credentials.Protect(user.Password),
            _ => null,
        };
        await Reconfigure(async () =>
            {
                // Saving the values Check just accepted corrects refused access even
                // when they equal the saved ones.
                var verified = _checkedAccount == account;
                var allowance = changed
                    ? await RequireSupplier(account.SupplierId)
                        .Allowance(account)
                        .ConfigureAwait(false)
                    : _allowance;
                await Run(
                        connection =>
                        {
                            Execute(
                                connection,
                                """
                                UPDATE subtitle_settings SET supplier=$supplier, username=$username, secret=$secret WHERE singleton=1;
                                """,
                                ("$supplier", (int)account.SupplierId),
                                ("$username", username),
                                ("$secret", secret)
                            );
                            if (changed)
                            {
                                policy.Succeed(
                                    connection,
                                    RequireSupplier(account.SupplierId).Authentication(account)
                                );
                                ChangeAccount(connection, account.SupplierId);
                            }
                            else if (verified)
                            {
                                MakeDue(connection, SubtitleOutcome.Unavailable);
                            }
                            return true;
                        },
                        _lifetime.Token
                    )
                    .ConfigureAwait(false);
                _account = account;
                _allowance = allowance;
                if (changed)
                {
                    _retryCommands.Clear();
                    _check = AccountCheck.Unchecked;
                    _reach = SupplierReach.Ok;
                }
                if (verified)
                    Answered(SubtitleFailure.None);
                _checkedAccount = null;
            })
            .ConfigureAwait(false);
    }

    internal async Task Check(Draft? draft = null, CancellationToken cancellation = default)
    {
        var account = draft is null ? _account : Interpret(draft);
        await Ask(
                cancellation,
                async pending =>
                {
                    try
                    {
                        await RequireSupplier(account.SupplierId)
                            .Check(http, account, pending)
                            .ConfigureAwait(false);
                        if (draft is null && _check == AccountCheck.Refused)
                            await Run(
                                    connection =>
                                    {
                                        MakeDue(connection, SubtitleOutcome.Unavailable);
                                        return true;
                                    },
                                    pending
                                )
                                .ConfigureAwait(false);
                        lock (_requestSync)
                        {
                            pending.ThrowIfCancellationRequested();
                            if (draft is not null)
                                _checkedAccount = account;
                            else if (_account == account)
                                Answered(SubtitleFailure.None);
                        }
                    }
                    catch (SubtitleException error)
                    {
                        if (!pending.IsCancellationRequested)
                        {
                            if (
                                error.Reason == SubtitleFailure.Authentication
                                && _checkedAccount == account
                            )
                                _checkedAccount = null;
                            if (draft is null && _account == account)
                                Answered(error.Reason);
                        }
                        throw;
                    }
                }
            )
            .ConfigureAwait(false);
    }

    // Waits for _operation as the person's own operation, which the worker's
    // step gives way to before its next search request.
    private async Task TakeForPerson(CancellationToken cancellation)
    {
        Interlocked.Increment(ref _personWaiting);
        try
        {
            await _operation.WaitAsync(cancellation).ConfigureAwait(false);
        }
        finally
        {
            Interlocked.Decrement(ref _personWaiting);
        }
    }

    // Ends an operation the person started: the views show its result, and
    // the worker continues.
    private void ReleaseForPerson()
    {
        _operation.Release();
        Notify();
        Wake();
    }

    // Runs an operation that asks the supplier for the person, ahead of the
    // worker's next search. It belongs to the configuration it started under,
    // so a configuration change ends it, waiting or running. The supplier's
    // reply can change the allowance, so the allowance is read again.
    private async Task<T> Ask<T>(
        CancellationToken cancellation,
        Func<CancellationToken, Task<T>> operation
    )
    {
        Requests requests;
        lock (_requestSync)
        {
            requests = _requests;
        }
        using var pending = CancellationTokenSource.CreateLinkedTokenSource(
            requests.Token,
            _lifetime.Token,
            cancellation
        );
        var taken = false;
        try
        {
            await TakeForPerson(pending.Token).ConfigureAwait(false);
            taken = true;
            return await operation(pending.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (Interrupted(requests, cancellation))
        {
            throw new SubtitleSettingsChangedException();
        }
        finally
        {
            if (taken)
            {
                try
                {
                    await RefreshAllowance().ConfigureAwait(false);
                }
                finally
                {
                    ReleaseForPerson();
                }
            }
        }
    }

    private Task Ask(CancellationToken cancellation, Func<CancellationToken, Task> operation) =>
        Ask(
            cancellation,
            async pending =>
            {
                await operation(pending).ConfigureAwait(false);
                return true;
            }
        );

    private bool PersonWaits => Volatile.Read(ref _personWaiting) > 0;

    // Keep the reason with the requests it ended. A later settings write
    // cannot turn a disconnect or a route change into a settings failure.
    private sealed class Requests(CancellationTokenSource source)
    {
        internal CancellationTokenSource Source { get; } = source;
        internal CancellationToken Token { get; } = source.Token;
        internal bool SettingsChanged { get; set; }
    }

    private bool Interrupted(Requests? requests, CancellationToken stop) =>
        requests is { SettingsChanged: true, Token.IsCancellationRequested: true }
        && !stop.IsCancellationRequested
        && !_closing;

    private void Invalidate(bool settingsChanged = false)
    {
        lock (_requestSync)
        {
            ReportWorkWaiting();
            _requests.SettingsChanged = settingsChanged;
            _requests.Source.Cancel();
            _requests.Source.Dispose();
            _requests = new(CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token));
        }
    }

    // Records the supplier's answer to the saved account. Only a success or a
    // refusal says something about access, so a failure to reach the
    // supplier never hides a refusal. A format failure belongs to one movie
    // and a used-up allowance to Allowance, but both are replies, so the
    // supplier was reached. Failure reads an unconfigured or unavailable
    // supplier from the setup itself.
    private void Answered(SubtitleFailure answer)
    {
        switch (answer)
        {
            case SubtitleFailure.None:
                _check = AccountCheck.Verified;
                _reach = SupplierReach.Ok;
                break;
            case SubtitleFailure.Authentication:
                _check = AccountCheck.Refused;
                // A later refusal outdates an earlier dialog check of the
                // same values, so saving them unchanged checks nothing.
                if (_checkedAccount == _account)
                    _checkedAccount = null;
                break;
            case SubtitleFailure.Network:
                _reach = SupplierReach.Network;
                break;
            case SubtitleFailure.Route:
                _reach = SupplierReach.Route;
                break;
            case SubtitleFailure.Format or SubtitleFailure.Quota:
                _reach = SupplierReach.Ok;
                break;
        }
    }

    // Runs a request to the supplier for the saved account, and records its
    // failure whether a job or the person asked. The caller records a success.
    private async Task<T> RecordFailure<T>(Func<Task<T>> request)
    {
        try
        {
            return await request().ConfigureAwait(false);
        }
        catch (SubtitleException error)
        {
            Answered(error.Reason);
            throw;
        }
        catch (RequestBlockedException error)
            when (error.Block.Kind == RequestBlockKind.Attention)
        {
            Answered(SubtitleFailure.Authentication);
            throw;
        }
    }

    private void Notify() => Changed?.Invoke(this, EventArgs.Empty);

    // Every statement of Acquisition itself passes here, so its SQLite failure
    // is recorded once and stays until Initialize or Reconcile completes.
    private async Task<T> Run<T>(Func<SqliteConnection, T> action, CancellationToken cancellation)
    {
        try
        {
            return await database.Run(action, cancellation).ConfigureAwait(false);
        }
        catch (SqliteException error)
        {
            _databaseFailure = error;
            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        // Running subtitle work ends first, the person's scan or search
        // included, so a queued settings write waits for none of it and is
        // still saved. A write that changes jobs replaces _requests with a
        // source that _lifetime ends below.
        lock (_requestSync)
        {
            _closing = true;
            _requests.Source.Cancel();
        }
        await _saves.ConfigureAwait(false);
        _disposed = true;
        _lifetime.Cancel();
        Task?[] background;
        lock (_requestSync)
        {
            background = [_reconciliation?.Completion, _inspection?.Completion];
        }
        if (_worker is not null)
            await _worker.ConfigureAwait(false);
        foreach (var task in background)
            if (task is not null)
            {
                try
                {
                    await task.ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
                catch (Exception error)
                {
                    System.Diagnostics.Debug.WriteLine(error);
                }
            }
        foreach (var run in new[] { _manualWork, _automaticWork })
            if (run is not null)
            {
                await run.Stopped.ConfigureAwait(false);
                await run.Finish().ConfigureAwait(false);
            }
        await _operation.WaitAsync().ConfigureAwait(false);
        _operation.Release();
        _requests.Source.Dispose();
        _lifetime.Dispose();
    }
}

/// <summary>The values the account dialog edits for one supplier.</summary>
internal sealed record Draft(SubtitleSupplier SupplierId, AccountInput Input);

internal sealed record FileFailure(string Path, SubtitleFailure Reason);

/// <summary>
/// The account a supplier serves: none of the person's own, which uses the
/// key built into the release and does not sign in, the person's own API key,
/// a sign-in, or a sign-in that waits for its password.
/// </summary>
internal abstract record Account
{
    private Account(SubtitleSupplier supplierId) => SupplierId = supplierId;

    internal SubtitleSupplier SupplierId { get; }

    internal sealed record BuiltIn(SubtitleSupplier SupplierId) : Account(SupplierId);

    internal sealed record OwnKey(SubtitleSupplier SupplierId, string Key) : Account(SupplierId);

    internal sealed record SignedIn(SubtitleSupplier SupplierId, string Username, string Password)
        : Account(SupplierId);

    /// <summary>
    /// A saved sign-in whose password could not be read. It sends nothing
    /// until the person enters the password again.
    /// </summary>
    internal sealed record PasswordNeeded(SubtitleSupplier SupplierId, string Username)
        : Account(SupplierId);

    // Keeps the key and password out of logs.
    public sealed override string ToString() => SupplierId.ToString();
}

internal sealed class SubtitleException(SubtitleFailure reason, DateTimeOffset? retryAt = null)
    : Exception(reason.ToString()), IFailure
{
    internal SubtitleFailure Reason { get; } = reason;
    internal DateTimeOffset? RetryAt { get; } = retryAt;

    internal static string Describe(Strings text, SubtitleFailure reason) =>
        text.Get("subtitles", "failure_" + reason.ToString().ToLowerInvariant());

    public string Describe(Strings text) => Describe(text, Reason);
}

/// <summary>
/// A running Find stopped because the subtitle setup changed under it: the
/// settings, the connection to the engine or the network route.
/// </summary>
internal sealed class FindInterruptedException() : Exception("Find was interrupted."), IFailure
{
    public string Describe(Strings text) => text.Get("subtitles", "find_interrupted");
}

internal sealed class SubtitleSettingsChangedException()
    : Exception("Subtitle settings changed."), IFailure
{
    public string Describe(Strings text) => text.Get("subtitles", "settings_changed");
}

/// <summary>
/// The worker's step stopped before a search request so the person's own
/// operation runs first. Its job stays due as it was: no retry delay starts.
/// </summary>
internal sealed class StepYieldedException() : Exception("The subtitle step gave way to the person.");
