using System.Diagnostics;
using Microsoft.Data.Sqlite;

namespace Syno.TinyTorrent.Shared.Network;

internal sealed partial class RequestPolicy
{
    private static readonly TimeSpan MaximumWait = TimeSpan.FromHours(24);
    private readonly SemaphoreSlim _admission = new(1);
    private readonly Dictionary<(string Provider, string Identity), long> _starts = [];

    internal async Task Reserve(
        OutboundRequest request,
        FreshRequest? fresh,
        CancellationToken cancellation
    )
    {
        var pacing = request.Pacing;
        var scope = (pacing.ProviderId, pacing.Identity);
        while (true)
        {
            TimeSpan delay;
            await _admission.WaitAsync(cancellation).ConfigureAwait(false);
            try
            {
                delay = _starts.TryGetValue(scope, out var start)
                    ? TimeSpan.FromSeconds(1) - Stopwatch.GetElapsedTime(start)
                    : TimeSpan.Zero;
                if (delay <= TimeSpan.Zero)
                {
                    delay = await database
                        .Run(
                            connection =>
                            {
                                var now = DateTimeOffset.UtcNow;
                                var full = Full(connection, request, now);
                                if (Judge(connection, request.Scopes, full, fresh) is { } block)
                                {
                                    throw new RequestBlockedException(block);
                                }
                                using var command = AccessCommand(connection, pacing);
                                // A start saved while the PC clock was ahead would hold
                                // the request until the clock reaches it.
                                command.CommandText = """
                                    DELETE FROM request_usage WHERE started<=$oldest;
                                    SELECT MAX(started) FROM request_usage WHERE provider_id=$provider AND identity=$identity
                                        AND started<=$now;
                                    """;
                                command.Parameters.AddWithValue("$now", now.UtcTicks);
                                command.Parameters.AddWithValue(
                                    "$oldest",
                                    now.AddDays(-1).UtcTicks
                                );
                                // Saved spacing also prevents reopening from admitting an immediate second start.
                                if (
                                    command.ExecuteScalar() is long last
                                    && last > now.AddSeconds(-1).UtcTicks
                                )
                                {
                                    return new DateTimeOffset(last, TimeSpan.Zero).AddSeconds(1) - now;
                                }
                                var retention =
                                    request.Windows.Count == 0
                                        ? TimeSpan.FromSeconds(1)
                                        : request.Windows.Max(window => window.Duration);
                                command.Parameters.AddWithValue(
                                    "$since",
                                    (now - retention).UtcTicks
                                );
                                command.CommandText = """
                                    DELETE FROM request_usage WHERE provider_id=$provider AND identity=$identity AND started<=$since;
                                    INSERT INTO request_usage(provider_id,identity,started) VALUES($provider,$identity,$now);
                                    """;
                                command.ExecuteNonQuery();
                                return TimeSpan.Zero;
                            },
                            cancellation
                        )
                        .ConfigureAwait(false);
                    if (delay <= TimeSpan.Zero)
                    {
                        _starts[scope] = Stopwatch.GetTimestamp();
                        return;
                    }
                }
            }
            finally
            {
                _admission.Release();
            }
            await Task.Delay(delay, cancellation).ConfigureAwait(false);
        }
    }

    internal Task<RequestBlock?> Read(ProviderAccess access, CancellationToken cancellation) =>
        Read((ProviderAccess[])[access], cancellation);

    internal Task<RequestBlock?> Read(
        IReadOnlyList<ProviderAccess> scopes,
        CancellationToken cancellation
    ) => database.Run(connection => Read(connection, scopes), cancellation);

    internal RequestBlock? Read(SqliteConnection connection, IReadOnlyList<ProviderAccess> scopes) =>
        Judge(connection, scopes, full: null, fresh: null);

    /// <summary>
    /// What stops <paramref name="request"/> now, as <see cref="Reserve"/>
    /// judges it, or null when it may start. It reserves nothing.
    /// </summary>
    internal Task<RequestBlock?> Read(OutboundRequest request, CancellationToken cancellation) =>
        database.Run(connection => Read(connection, request), cancellation);

    internal RequestBlock? Read(SqliteConnection connection, OutboundRequest request) =>
        Judge(
            connection,
            request.Scopes,
            Full(connection, request, DateTimeOffset.UtcNow),
            fresh: null
        );

    // Decides what stops a request, for the request itself and for the views
    // that show why work waits, so a view never shows refused work as running.
    // A wait the provider asked for and a refusal come first, because only the
    // provider or the person ends them. A full rate window follows. A backoff
    // is last, because a fresh request may pass it.
    private static RequestBlock? Judge(
        SqliteConnection connection,
        IEnumerable<ProviderAccess> scopes,
        RequestBlock? full,
        FreshRequest? fresh
    )
    {
        var now = DateTimeOffset.UtcNow;
        // A request waits for all its holds, so the longest one of a kind says
        // when it can start.
        var holds = scopes
            .SelectMany(scope => Holds(connection, scope))
            .Where(hold => hold.Block.RetryAt is null || hold.Block.RetryAt > now)
            .OrderBy(hold => hold.Block.Kind == RequestBlockKind.RemoteWait ? 0 : 1)
            .ThenByDescending(hold => hold.Block.RetryAt)
            .ToArray();
        foreach (var hold in holds.Where(hold => hold.Block.Kind != RequestBlockKind.Backoff))
        {
            var rechecked =
                hold.Block.Kind == RequestBlockKind.Attention
                && fresh?.Command.Recheck == true
                && fresh.Admit(hold.Access, hold.Checked);
            if (!rechecked)
            {
                return hold.Block;
            }
        }
        if (full is not null)
        {
            return full;
        }
        foreach (var hold in holds.Where(hold => hold.Block.Kind == RequestBlockKind.Backoff))
        {
            if (fresh?.Admit(hold.Access, hold.Checked) != true)
            {
                return hold.Block;
            }
        }
        return null;
    }

    // The block of the request's rate windows until each has room again, or
    // null when each has room now.
    private static RequestBlock? Full(
        SqliteConnection connection,
        OutboundRequest request,
        DateTimeOffset now
    )
    {
        using var command = AccessCommand(connection, request.Pacing);
        // A window is full when its last Maximum starts all lie within it, and
        // has room when the oldest of them leaves it. A start later than now was
        // saved while the PC clock was ahead, and does not count.
        command.CommandText = """
            SELECT started FROM request_usage
            WHERE provider_id=$provider AND identity=$identity AND started>$since AND started<=$now
            ORDER BY started DESC LIMIT 1 OFFSET $newer;
            """;
        command.Parameters.AddWithValue("$now", now.UtcTicks);
        var since = command.Parameters.AddWithValue("$since", 0L);
        var newer = command.Parameters.AddWithValue("$newer", 0);
        DateTimeOffset? due = null;
        foreach (var window in request.Windows)
        {
            since.Value = (now - window.Duration).UtcTicks;
            newer.Value = window.Maximum - 1;
            if (command.ExecuteScalar() is long started)
            {
                var room = new DateTimeOffset(started, TimeSpan.Zero) + window.Duration;
                due = due > room ? due : room;
            }
        }
        return due is null ? null : new(RequestBlockKind.Allowance, due);
    }

    internal Task<RequestBlock> Fail(ProviderAccess access, RequestBlock block) =>
        database.Run(connection =>
        {
            var now = DateTimeOffset.UtcNow;
            using var command = AccessCommand(connection, access);
            command.Parameters.AddWithValue("$reason", (int)block.Kind);
            command.CommandText = """
                SELECT failures FROM request_holds WHERE provider_id=$provider AND identity=$identity
                    AND operation=$operation AND reason=$reason;
                """;
            var failures =
                block.Kind == RequestBlockKind.Backoff
                    ? Math.Min(16, Convert.ToInt32(command.ExecuteScalar()) + 1)
                    : 0;
            // A daily quota is the longest wait a provider has a reason to ask
            // for, so a later time is read as a damaged or hostile header.
            var asked = block.RetryAt > now + MaximumWait ? now + MaximumWait : block.RetryAt;
            DateTimeOffset? until = block.Kind switch
            {
                RequestBlockKind.Backoff => now.AddSeconds(
                    Math.Min(
                        3600,
                        30 * Math.Pow(2, failures - 1) * (1 + Random.Shared.NextDouble() * 0.1)
                    )
                ),
                RequestBlockKind.RemoteWait => asked > now ? asked : now.AddHours(1),
                RequestBlockKind.Attention => null,
                _ => throw new ArgumentOutOfRangeException(nameof(block)),
            };
            if (asked > until)
                until = asked;
            command.CommandText = """
                INSERT INTO request_holds(provider_id,identity,operation,reason,retry_at,failures,checked)
                VALUES($provider,$identity,$operation,$reason,$until,$failures,$checked)
                ON CONFLICT(provider_id,identity,operation,reason) DO UPDATE SET
                    retry_at=CASE WHEN excluded.reason=$remote THEN MAX(retry_at,excluded.retry_at)
                        ELSE excluded.retry_at END,
                    failures=excluded.failures,checked=excluded.checked;
                SELECT retry_at FROM request_holds WHERE provider_id=$provider AND identity=$identity
                    AND operation=$operation AND reason=$reason;
                """;
            command.Parameters.AddWithValue("$until", (object?)until?.UtcTicks ?? DBNull.Value);
            command.Parameters.AddWithValue("$failures", failures);
            command.Parameters.AddWithValue("$checked", now.UtcTicks);
            command.Parameters.AddWithValue("$remote", (int)RequestBlockKind.RemoteWait);
            var saved = command.ExecuteScalar();
            return new RequestBlock(
                block.Kind,
                saved is long ticks ? new(ticks, TimeSpan.Zero) : null
            );
        });

    internal Task Succeed(ProviderAccess access) =>
        database.Run(connection => Succeed(connection, access));

    internal int Succeed(SqliteConnection connection, ProviderAccess access)
    {
        using var command = AccessCommand(connection, access);
        command.CommandText = """
            DELETE FROM request_holds WHERE provider_id=$provider AND identity=$identity
                AND operation=$operation AND reason IN ($backoff,$attention);
            """;
        command.Parameters.AddWithValue("$backoff", (int)RequestBlockKind.Backoff);
        command.Parameters.AddWithValue("$attention", (int)RequestBlockKind.Attention);
        return command.ExecuteNonQuery();
    }

    private static List<AccessHold> Holds(SqliteConnection connection, ProviderAccess access)
    {
        using var command = AccessCommand(connection, access);
        command.CommandText = """
            SELECT reason,retry_at,checked,operation FROM request_holds
            WHERE provider_id=$provider AND identity=$identity AND operation IN ('',$operation);
            """;
        var holds = new List<AccessHold>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
            holds.Add(
                new(
                    new(
                        (RequestBlockKind)reader.GetInt32(0),
                        reader.IsDBNull(1) ? null : new(reader.GetInt64(1), TimeSpan.Zero)
                    ),
                    reader.GetInt64(2),
                    access with
                    {
                        Operation = reader.GetString(3),
                    }
                )
            );
        return holds;
    }

    private static SqliteCommand AccessCommand(SqliteConnection connection, ProviderAccess access)
    {
        var command = connection.CreateCommand();
        command.Parameters.AddWithValue("$provider", access.ProviderId);
        command.Parameters.AddWithValue("$identity", access.Identity);
        command.Parameters.AddWithValue("$operation", access.Operation);
        return command;
    }

    private sealed record AccessHold(RequestBlock Block, long Checked, ProviderAccess Access);
}

internal sealed record ProviderAccess(string ProviderId, string Identity, string Operation);

internal sealed record RateWindow(TimeSpan Duration, int Maximum);

internal sealed record OutboundRequest(ProviderAccess Access)
{
    internal IReadOnlyList<RateWindow> Windows { get; init; } = [];
    internal ProviderAccess? Authentication { get; init; }
    internal ProviderAccess? Allowance { get; init; }

    /// <summary>The access whose starts are spaced and counted in the windows.</summary>
    internal ProviderAccess Pacing => Allowance ?? Access;

    /// <summary>Every access whose holds stop the request.</summary>
    internal IEnumerable<ProviderAccess> Scopes =>
        new[] { Access, Authentication, Allowance }.OfType<ProviderAccess>().Distinct();
}

internal sealed class RetryCommand(long accepted)
{
    internal long Accepted { get; } = accepted;
    internal bool Recheck { get; init; }
    private readonly Dictionary<ProviderAccess, string> _probes = [];

    internal bool Admit(ProviderAccess access, string questionId, long observed)
    {
        if (observed > Accepted)
            return false;
        lock (_probes)
        {
            if (_probes.TryGetValue(access, out var previous))
                return previous == questionId;
            _probes.Add(access, questionId);
            return true;
        }
    }
}

internal sealed record FreshRequest(RetryCommand Command, RequestKey Key)
{
    /// <summary>
    /// A request the person makes now for <paramref name="access"/>, which
    /// tries once past a refusal or a backoff that an earlier request left.
    /// </summary>
    internal static FreshRequest Once(ProviderAccess access) =>
        new(
            new RetryCommand(DateTimeOffset.UtcNow.UtcTicks) { Recheck = true },
            RequestKey.Create(access.ProviderId, access.Operation, [])
        );

    internal bool Admit(ProviderAccess access, long observed) =>
        Command.Admit(access, Key.QuestionId, observed);
}
