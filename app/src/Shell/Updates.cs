using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Windows.Input;
using Syno.TinyTorrent.Shared;
using Syno.TinyTorrent.Shared.Engine;
using Syno.TinyTorrent.Shared.Network;
using Syno.TinyTorrent.Shared.Storage;

namespace Syno.TinyTorrent.Shell;

/// <summary>
/// Checks GitHub for a newer TinyTorrent and installs it at the person's request.
/// </summary>
internal sealed class Updates
{
    private readonly ProviderHttp _http;
    private readonly BackgroundWork _work;
    private readonly PipeClient _client;
    private readonly Setting _setting;
    private bool _allowed;
    private bool _closed;
    private ReleaseCheck? _releaseCheck;
    private StateFile<ReleaseCheck>? _cache;
    private Task? _loading;
    private Task? _check;
    private UpdateTrigger? _checking;
    private Task? _installation;
    private CancellationTokenSource? _request;

    /// <param name="client">Gives the data directory that holds the check's cache.</param>
    /// <param name="setting">Controls only the daily automatic check.</param>
    internal Updates(ProviderHttp http, BackgroundWork work, PipeClient client, Setting setting)
    {
        _http = http;
        _work = work;
        _client = client;
        _setting = setting;
        Check = new RelayCommand(() => _check = StartCheck(UpdateTrigger.Manual), () => CanAct);
        Install = new RelayCommand(StartInstall, () => HasUpdate && CanAct);
    }

    /// <summary>Raised on the UI thread when <see cref="HasUpdate"/> may have changed.</summary>
    internal event EventHandler? Changed;

    internal bool HasUpdate =>
        _releaseCheck?.Version is { } version && version > App.Version;

    internal ICommand Check { get; }
    internal ICommand Install { get; }

    private bool CanCheck => _allowed && !_closed;
    private bool CanAct =>
        !_closed && _checking is null && _installation is not { IsCompleted: false };

    // A check saved in the future, after the clock was wrong, counts as old.
    private bool IsDue =>
        _releaseCheck is not { } last
        || last.CheckedAt > DateTimeOffset.UtcNow
        || DateTimeOffset.UtcNow - last.CheckedAt >= TimeSpan.FromDays(1);

    /// <summary>
    /// Allows requests when the saved route is ready, and starts the daily
    /// check when its setting is on. The caller passes false while the proxy or
    /// adapter does not apply yet, so no request leaves without it. It calls
    /// this at every snapshot, so a check that is not due changes nothing.
    /// </summary>
    internal void Observe(bool allowed)
    {
        _allowed = allowed;
        if (!CanCheck || !_setting.IsOn && _checking == UpdateTrigger.Automatic)
        {
            _request?.Cancel();
            return;
        }
        if (_setting.IsOn && CanAct)
            _ = CheckWhenDue();
    }

    private async Task CheckWhenDue()
    {
        await Load();
        if (CanCheck && _setting.IsOn && CanAct && IsDue)
            _check = StartCheck(UpdateTrigger.Automatic);
    }

    // Reads the saved check once, as soon as the data directory is known.
    private Task Load()
    {
        if (_loading is null && _client.DataDirectory is { } directory)
            _loading = ReadSaved(directory);
        return _loading ?? Task.CompletedTask;
    }

    private async Task ReadSaved(string directory)
    {
        _cache = new(Path.Combine(directory, "updates.json"));
        _releaseCheck = await _cache.Read() ?? _releaseCheck;
        Raise();
    }

    /// <summary>
    /// Stops the check for good. The returned task completes when the check
    /// has ended and its result is saved.
    /// </summary>
    internal Task Close()
    {
        _closed = true;
        _request?.Cancel();
        Raise();
        return _check ?? Task.CompletedTask;
    }

    private void Raise()
    {
        Changed?.Invoke(this, EventArgs.Empty);
        ((RelayCommand)Check).Refresh();
        ((RelayCommand)Install).Refresh();
    }

    private async Task StartCheck(UpdateTrigger trigger)
    {
        _checking = trigger;
        Raise();
        try
        {
            await CheckRelease(trigger == UpdateTrigger.Automatic);
        }
        finally
        {
            _checking = null;
            Raise();
        }
    }

    private async Task CheckRelease(bool automatic)
    {
        // So a manual check keeps the version that an earlier one found.
        await Load();
        var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        _request = cancellation;
        var work = new CancellableWork(
            _work,
            new(
                new WorkDescription.Update(UpdatePhase.Checking),
                new WorkProgress.Unknown(),
                new WorkExecution.Running()
            ),
            cancellation: cancellation
        );
        var operation = work.Operation;
        try
        {
            if (!CanCheck)
                throw new UpdateException(UpdateFailure.Unavailable);
            if (automatic && !_setting.IsOn)
            {
                operation.Outcome = WorkOutcome.Cancelled;
                return;
            }
            // Saved before the request, so one that fails is still the day's check.
            _releaseCheck = new(DateTimeOffset.UtcNow, _releaseCheck?.Version);
            await SaveCheck(_releaseCheck);
            using var release = await Release.Latest(_http, App.Repository, work.Token);
            if (!CanCheck || automatic && !_setting.IsOn)
            {
                operation.Outcome = WorkOutcome.Cancelled;
                return;
            }
            if (!System.Version.TryParse(Release.Tag(release.RootElement), out var version))
                throw new UpdateException(UpdateFailure.Unavailable);
            version = new Version(
                version.Major,
                version.Minor,
                Math.Max(0, version.Build),
                Math.Max(0, version.Revision)
            );
            _releaseCheck = new(_releaseCheck.CheckedAt, version);
            Raise();
            await SaveCheck(_releaseCheck);
            operation.Summarize(HasUpdate ? "update_available" : "up_to_date", version);
            operation.ReportsSuccess = !automatic || HasUpdate;
            operation.Outcome = WorkOutcome.Completed;
        }
        catch (OperationCanceledException)
        {
            // The person stops a check with Cancel, or an automatic one by
            // turning its setting off. The timeout, a lost route and Close
            // fail it.
            var stopped = work.IsCancelling || automatic && !_setting.IsOn;
            operation.Outcome = stopped ? WorkOutcome.Cancelled : WorkOutcome.Failed;
            if (!stopped)
                operation.Error = new UpdateException(UpdateFailure.Unavailable);
            Debug.WriteLine("Update check cancelled.");
        }
        catch (Exception error)
            when (error
                    is UpdateException
                        or HttpRequestException
                        or JsonException
                        or IOException
                        or InvalidOperationException
            )
        {
            operation.Error = error;
            Debug.WriteLine($"Update check did not complete: {error.Message}");
        }
        finally
        {
            _request = null;
            await work.DisposeAsync();
        }
    }

    private async Task StartInstall()
    {
        _installation = InstallLatest();
        Raise();
        try
        {
            await _installation;
        }
        finally
        {
            Raise();
        }
    }

    // Downloads the latest release's installer, checks it and runs it. Setup
    // exits TinyTorrent through its coordinated Exit, replaces the program and
    // opens the window again, so this returns only when Setup fails.
    private async Task InstallLatest()
    {
        var work = new CancellableWork(
            _work,
            new(
                new WorkDescription.Update(UpdatePhase.Downloading),
                new WorkProgress.Unknown(),
                new WorkExecution.Running()
            )
        );
        var operation = work.Operation;
        var cancellation = work.Token;
        try
        {
            if (!CanCheck)
                throw new UpdateException(UpdateFailure.Unavailable);
            using var release = await Release.Latest(_http, App.Repository, cancellation);
            // installer/Build.ps1 gives the installer this name.
            var name = $"TinyTorrent-{Release.Tag(release.RootElement)}-x64-Setup.exe";
            var installer =
                Release.Asset(release.RootElement, name)
                ?? throw new UpdateException(UpdateFailure.Missing);
            var folder = Path.Combine(Path.GetTempPath(), "TinyTorrent-update");
            try
            {
                Directory.Delete(folder, recursive: true);
            }
            catch (DirectoryNotFoundException) { }
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, name);
            await Release.Download(
                _http,
                installer,
                path,
                progress => work.Report(work.Observation with { Progress = progress }),
                cancellation
            );
            await CheckInstaller(release.RootElement, name, path, cancellation);
            // Setup cannot be cancelled, so a Cancel until now stops it starting.
            cancellation.ThrowIfCancellationRequested();
            work.Report(
                new WorkObservation(
                    new WorkDescription.Update(UpdatePhase.Installing),
                    new WorkProgress.Unknown(),
                    new WorkExecution.Running(Cancellable: false)
                )
            );
            // OPEN tells Setup to open the window again, not only the engine.
            // OFFLINE stops its own downloads, which would not use the chosen
            // route. Setup shows its errors itself, because it closes this
            // window before it replaces the files.
            var options = "/SILENT /NORESTART /OPEN=1";
            if (!_http.IsDirect)
                options += " /OFFLINE=1";
            using var setup =
                Process.Start(new ProcessStartInfo(path, options) { UseShellExecute = false })
                ?? throw new UpdateException(UpdateFailure.Setup);
            await setup.WaitForExitAsync(CancellationToken.None);
            if (setup.ExitCode != 0)
            {
                Debug.WriteLine($"Update setup exited with code {setup.ExitCode}.");
                throw new UpdateException(UpdateFailure.Setup);
            }
            operation.ReportsSuccess = false;
            operation.Outcome = WorkOutcome.Completed;
        }
        catch (OperationCanceledException)
        {
            operation.Outcome = cancellation.IsCancellationRequested
                ? WorkOutcome.Cancelled
                : WorkOutcome.Failed;
        }
        catch (Exception error)
            when (error
                    is UpdateException
                        or HttpRequestException
                        or JsonException
                        or IOException
                        or UnauthorizedAccessException
                        or InvalidDataException
                        or InvalidOperationException
                        or Win32Exception
            )
        {
            operation.Error = error;
            Debug.WriteLine($"Update did not install: {error.Message}");
        }
        finally
        {
            await work.DisposeAsync();
        }
    }

    // A TinyTorrent with a trusted signature runs only an installer with a
    // trusted signature from the same publisher, so an unsigned file never
    // replaces a signed installation. Any other TinyTorrent compares the
    // installer with the checksum that the release publishes beside it.
    private async Task CheckInstaller(
        JsonElement release,
        string name,
        string path,
        CancellationToken cancellation
    )
    {
        if (
            Environment.ProcessPath is { } program
            && Authenticode.TrustedPublisher(program) is { } publisher
        )
        {
            if (Authenticode.TrustedPublisher(path) != publisher)
                throw new UpdateException(UpdateFailure.Signature);
            return;
        }
        var checksum =
            Release.Asset(release, name + ".sha256")
            ?? throw new UpdateException(UpdateFailure.Missing);
        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            await Release.Locate(_http, checksum, cancellation)
        );
        var reply = await _http.Send(request, ProviderHttp.JsonLimit, cancellation);
        if (reply.Status != HttpStatusCode.OK)
            throw new HttpRequestException("The checksum was refused.", null, reply.Status);
        var expected = Encoding.ASCII.GetString(reply.Bytes).Split(' ', 2)[0].Trim();
        if (!await Release.Matches(path, expected, cancellation))
            throw new UpdateException(UpdateFailure.Checksum);
    }

    private async Task SaveCheck(ReleaseCheck check)
    {
        if (_cache is not null)
            await _cache.Save(check);
    }

    private sealed record ReleaseCheck(DateTimeOffset CheckedAt, Version? Version);
}

internal sealed class UpdateException(UpdateFailure reason) : Exception(reason.ToString()), IFailure
{
    internal UpdateFailure Reason { get; } = reason;

    public string Describe(Strings text) =>
        text.Get("about", "update_" + Reason.ToString().ToLowerInvariant());
}
