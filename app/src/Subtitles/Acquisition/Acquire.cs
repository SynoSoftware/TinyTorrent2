using Microsoft.Data.Sqlite;
using Syno.TinyTorrent.Shared;
using Syno.TinyTorrent.Shared.Diagnostics;
using Syno.TinyTorrent.Shared.Network;

namespace Syno.TinyTorrent.Subtitles;

internal sealed partial class Acquisition
{
    private readonly SemaphoreSlim _signal = new(0, 1);
    private readonly Dictionary<string, long> _batch = new(StringComparer.OrdinalIgnoreCase);

    // The batch's first subtitles that still belong to a movie a search can
    // serve. Only the files and the settings change it, so RefreshCounts derives
    // it and a finished job does not.
    private HashSet<string> _batchPaths = [];
    private bool CanAcquire => _connected && Ready && !NeedsSetup(Failure);
    internal bool CanFind => _connected && Ready && !Finding;

    // These failures persist until the person changes the supplier setup, so
    // work waits instead of retrying.
    private static bool NeedsSetup(SubtitleFailure reason) =>
        reason
            is SubtitleFailure.Authentication
                or SubtitleFailure.Unconfigured
                or SubtitleFailure.Unavailable;

    private void ReportWorkWaiting()
    {
        lock (_requestSync)
        {
            foreach (var run in new[] { _manualWork, _automaticWork })
            {
                if (run is not null)
                {
                    run.Report(run.Observation.Progress, new WorkExecution.Waiting());
                }
            }
        }
    }

    private void Wake()
    {
        if (!_disposed && _signal.CurrentCount == 0)
        {
            try
            {
                _signal.Release();
            }
            catch (SemaphoreFullException) { }
        }
    }

    private async Task Pump()
    {
        var delay = Timeout.InfiniteTimeSpan;
        try
        {
            while (!_lifetime.IsCancellationRequested)
            {
                await _signal.WaitAsync(delay, _lifetime.Token).ConfigureAwait(false);
                delay = Timeout.InfiniteTimeSpan;
                if (!CanAcquire && !HasDeletions)
                    continue;
                await _operation.WaitAsync(_lifetime.Token).ConfigureAwait(false);
                try
                {
                    await DeleteAccepted().ConfigureAwait(false);
                    while (CanAcquire)
                    {
                        CancellationToken cancellation;
                        lock (_requestSync)
                            cancellation = _requests.Token;
                        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                        var jobs = await Run(Waiting, cancellation).ConfigureAwait(false);
                        var target = await Run(
                                connection =>
                                    jobs.Where(job => job.RetryAt <= now)
                                        .Select(job => LoadJob(connection, job.Job))
                                        .FirstOrDefault(job => job is not null),
                                cancellation
                            )
                            .ConfigureAwait(false);
                        if (target is null)
                        {
                            var later = jobs.Where(job => job.RetryAt > now).ToArray();
                            if (later.Length > 0)
                            {
                                var remaining = later.Min(job => job.RetryAt) - now;
                                delay = TimeSpan.FromSeconds(
                                    Math.Min(remaining, int.MaxValue / 1000)
                                );
                            }
                            break;
                        }
                        if (Accepted(target.Path, target.Language, target.Manual) is not { } run)
                            continue;
                        using (
                            var request = CancellationTokenSource.CreateLinkedTokenSource(
                                cancellation,
                                run.Token
                            )
                        )
                        {
                            run.Report(run.Observation.Progress, new WorkExecution.Running());
                            await AcquireAlone(target, request.Token).ConfigureAwait(false);
                        }
                        await RefreshWork().ConfigureAwait(false);
                        delay = TimeSpan.Zero;
                        break;
                    }
                }
                catch (StepYieldedException)
                {
                    // The step runs again as soon as the person's operation,
                    // which waits ahead of it for _operation, ends.
                    ReportWorkWaiting();
                    delay = TimeSpan.Zero;
                }
                catch (OperationCanceledException)
                {
                    System.Diagnostics.Debug.WriteLine("Subtitle acquisition cancelled.");
                    ReportWorkWaiting();
                }
                catch (SqliteException error)
                {
                    _databaseFailure = error;
                }
                catch (Exception error)
                {
                    // The worker serves every later job, so it tries again
                    // instead of ending here.
                    Log(error);
                    ReportWorkWaiting();
                    delay = TimeSpan.FromMinutes(1);
                }
                finally
                {
                    _operation.Release();
                    Notify();
                }
            }
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
            System.Diagnostics.Debug.WriteLine(
                "Subtitle worker wait cancelled: worker is stopping."
            );
        }
    }

    // Runs one job so that a failure nobody expected ends that job alone and
    // the other movies keep their searches.
    private async Task AcquireAlone(Target target, CancellationToken cancellation)
    {
        try
        {
            await Acquire(target, cancellation).ConfigureAwait(false);
        }
        catch (Exception error)
            when (error
                    is not (OperationCanceledException or StepYieldedException or SqliteException)
            )
        {
            Log(error);
            ReportFile(target.Path, SubtitleFailure.Format);
            await SetOutcome(target, SubtitleOutcome.Failed, null, cancellation)
                .ConfigureAwait(false);
        }
    }

    private void Log(Exception error)
    {
        System.Diagnostics.Debug.WriteLine(error);
        if (LogDirectory is { } directory)
        {
            ExceptionLog.Write(directory, error, "Subtitle work");
        }
    }

    private async Task Validate(Target target, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        if (!_connected || !Enabled && !target.Manual)
            throw new OperationCanceledException(cancellation);
        var current = await Run(
                connection => Current(connection, target.Videos.Where(video => video.Eligible)),
                cancellation
            )
            .ConfigureAwait(false);
        if (!current)
            throw new OperationCanceledException(cancellation);
    }

    private async Task Acquire(Target target, CancellationToken cancellation)
    {
        try
        {
            await Validate(target, cancellation).ConfigureAwait(false);
            if (
                !target.Manual
                && target.Reference is null
                && await Run(connection => Recorded(connection, target), cancellation)
                    .ConfigureAwait(false)
            )
            {
                await Complete(target).ConfigureAwait(false);
                return;
            }
            if (!target.Manual && SubtitleFile.Exists(target.Path))
            {
                await Record(target, false, cancellation).ConfigureAwait(false);
                await Complete(target).ConfigureAwait(false);
                return;
            }
            if (target.Reference is { } reference)
            {
                // ChangeAccount drops references on a supplier change, so a
                // stored reference always belongs to the current supplier.
                var prefix = SupplierId + ":";
                var cached = new SubtitleCandidate(
                    target.Language,
                    string.Empty,
                    string.Empty,
                    reference[prefix.Length..]
                )
                {
                    Exact = target.Match == SubtitleMatch.Exact,
                };
                var cachedLookup = LookupFor(target) with { Fresh = Fresh(target) };
                await SaveMatch(target, cached, cachedLookup, cancellation).ConfigureAwait(false);
                return;
            }
            var stage = await Run(connection => RefreshStage(connection, target), cancellation)
                .ConfigureAwait(false);
            var hashing = Supplier?.SupportsHash == true && stage == SubtitleStage.Complete;
            var video = target.Videos.FirstOrDefault(value =>
                value.Eligible && (!hashing || value.CanHash) && SubtitleFile.Exists(value.Path)
            );
            if (video is null)
            {
                // An unfinished or moving torrent may not have its file in
                // place yet; a finished movie at rest that is missing from its
                // folder gets no subtitle.
                var eligible = target.Videos.Where(value => value.Eligible).ToArray();
                if (
                    target.Complete
                    && !eligible.Any(value => SubtitleFile.Exists(value.Path))
                    && await Run(
                            connection => Current(connection, eligible, readable: true),
                            cancellation
                        )
                        .ConfigureAwait(false)
                )
                {
                    ReportFile(target.Path, SubtitleFailure.Missing);
                    await SetOutcome(target, SubtitleOutcome.Failed, null, cancellation)
                        .ConfigureAwait(false);
                    return;
                }
                await SetOutcome(
                        target,
                        SubtitleOutcome.Pending,
                        DateTimeOffset.UtcNow.AddMinutes(1),
                        cancellation
                    )
                    .ConfigureAwait(false);
                return;
            }
            async Task ValidateLookup(CancellationToken token)
            {
                await Validate(target, token).ConfigureAwait(false);
                if (!hashing)
                    return;
                var current = await Run(
                        connection => Current(connection, (Video[])[video], readable: true),
                        token
                    )
                    .ConfigureAwait(false);
                if (!current)
                    throw new OperationCanceledException(token);
            }
            string? hash = null;
            if (hashing)
            {
                await ValidateLookup(cancellation).ConfigureAwait(false);
                hash = await SubtitleFile
                    .Hash(video.Path, video.Size, cancellation)
                    .ConfigureAwait(false);
                await ValidateLookup(cancellation).ConfigureAwait(false);
                if (hash is null)
                {
                    await SetOutcome(target, SubtitleOutcome.Pending, null, cancellation)
                        .ConfigureAwait(false);
                    return;
                }
            }
            var lookup = LookupFor(target) with
            {
                Validate = ValidateLookup,
                Hash = hash,
                Size = video.Size,
                Stage = stage,
                Fresh = Fresh(target),
                GivesWay = () => PersonWaits,
            };
            var matches = await Lookup(lookup, cancellation).ConfigureAwait(false);
            await ValidateLookup(cancellation).ConfigureAwait(false);
            if (matches.Count == 0)
            {
                await RecordNoMatch(target, cancellation).ConfigureAwait(false);
                return;
            }
            await Run(
                    connection =>
                    {
                        for (var index = 0; index < matches.Count; index++)
                        {
                            var pending = target with
                            {
                                Rank = index + 1,
                                Path = SubtitleFile.Destination(
                                    video.FinalPath,
                                    target.Language,
                                    index + 1
                                ),
                            };
                            if (
                                index > 0
                                && !Accept(connection, pending, target.Manual, target.Guesses)
                            )
                                continue;
                            Hold(connection, pending, matches[index]);
                            if (_batch.TryGetValue(target.Path, out var entry))
                                _batch[pending.Path] = entry;
                            lock (_requestSync)
                                Accepted(target.Path, target.Language, target.Manual)
                                    ?.Jobs.Add(new(pending.Path, pending.Language, pending.Manual));
                        }
                        return true;
                    },
                    cancellation
                )
                .ConfigureAwait(false);
            await SaveMatch(target, matches[0], lookup, cancellation).ConfigureAwait(false);
        }
        catch (RequestBlockedException error)
        {
            if (error.Block.Kind == RequestBlockKind.Attention)
                Answered(SubtitleFailure.Authentication);
            await SetOutcome(
                    target,
                    error.Block.Kind == RequestBlockKind.Attention ? SubtitleOutcome.Unavailable
                        : error.Block.RetryAt is null ? SubtitleOutcome.Blocked
                        : SubtitleOutcome.Pending,
                    error.Block.RetryAt,
                    cancellation
                )
                .ConfigureAwait(false);
        }
        catch (SubtitleException error)
        {
            Answered(error.Reason);
            if (error.Reason == SubtitleFailure.Format)
                ReportFile(target.Path, error.Reason);
            var outcome =
                error.Reason == SubtitleFailure.Format ? SubtitleOutcome.Failed
                : NeedsSetup(error.Reason) ? SubtitleOutcome.Unavailable
                : SubtitleOutcome.Pending;
            await SetOutcome(target, outcome, error.RetryAt, cancellation).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        {
            System.Diagnostics.Debug.WriteLine(
                $"Subtitle lookup cancelled ({target.Language}): target changed."
            );
            await SetOutcome(target, SubtitleOutcome.Pending, null, cancellation)
                .ConfigureAwait(false);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            await SaveFailed(target, target.Path, cancellation).ConfigureAwait(false);
        }
        finally
        {
            await RefreshAllowance().ConfigureAwait(false);
        }
    }

    private Task SaveFailed(Target job, string path, CancellationToken cancellation)
    {
        bool report;
        lock (_requestSync)
        {
            report = !_failedSaves.Values.Contains(path, StringComparer.OrdinalIgnoreCase);
            _failedSaves[job.Path] = path;
        }
        if (report)
            ReportFile(path, SubtitleFailure.Save);
        // A folder that refuses the file refuses it again, so the job waits
        // for Reconcile or Find instead of retrying on a timer.
        _saveFailed = true;
        return SetOutcome(job, SubtitleOutcome.Unavailable, null, cancellation);
    }

    private async Task SaveMatch(
        Target target,
        SubtitleCandidate match,
        SubtitleLookup lookup,
        CancellationToken cancellation
    )
    {
        var reference = SupplierId + ":" + match.Reference;
        var saved = await Run(
                connection =>
                {
                    using var command = connection.CreateCommand();
                    command.CommandText = """
                        SELECT DISTINCT o.path,o.reference FROM subtitle_outputs o
                        JOIN subtitle_output_sources s USING(path,language)
                        JOIN collected_files f ON f.origin=s.origin AND f.file_index=s.file_index
                        JOIN locations l ON l.entry_id=f.entry_id
                        WHERE f.entry_id=$entry AND o.language=$language AND s.movie_path=l.path COLLATE PATH;
                        """;
                    command.Parameters.AddWithValue("$entry", target.Videos[0].EntryId);
                    command.Parameters.AddWithValue("$language", target.Language);
                    using var reader = command.ExecuteReader();
                    var outputs = new List<(string Path, string? Reference)>();
                    while (reader.Read())
                        outputs.Add(
                            (reader.GetString(0), reader.IsDBNull(1) ? null : reader.GetString(1))
                        );
                    return outputs;
                },
                cancellation
            )
            .ConfigureAwait(false);
        var present = saved.Where(output => SubtitleFile.Exists(output.Path)).ToArray();
        if (
            !present.Any(output => output.Reference == reference)
            && (match.Exact || present.Length < target.Guesses)
        )
        {
            var destination = Vacant(target);
            try
            {
                await Download(destination, match, lookup, cancellation).ConfigureAwait(false);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                await SaveFailed(target, destination.Path, cancellation).ConfigureAwait(false);
                return;
            }
        }
        await Complete(target, match.Exact ? SubtitleMatch.Exact : SubtitleMatch.Likely)
            .ConfigureAwait(false);
    }

    // The first rank without a file beside the video, so a new subtitle never
    // replaces one already there.
    private static Target Vacant(Target target)
    {
        var rank = 1;
        var path = SubtitleFile.Destination(target.Videos[0].FinalPath, target.Language, rank);
        while (SubtitleFile.Exists(path))
            path = SubtitleFile.Destination(target.Videos[0].FinalPath, target.Language, ++rank);
        return target with { Path = path, Rank = rank };
    }

    private async Task<bool> Download(
        Target target,
        SubtitleCandidate candidate,
        SubtitleLookup lookup,
        CancellationToken cancellation
    )
    {
        await lookup.Validate(cancellation).ConfigureAwait(false);
        // A folder that refuses the file fails here, before the download
        // spends the supplier's allowance.
        SubtitleFile.Probe(target.Path);
        var request = new LookupRequest(
            RequestKey.Create(
                RequireSupplier(SupplierId).ProviderId,
                "download",
                (string[])[candidate.Reference]
            )
        );
        if (
            await policy
                .Read(request, cancellation, lookup.Fresh?.Command.Accepted ?? 0)
                .ConfigureAwait(false) is
            { } block
        )
            throw new RequestBlockedException(block);
        byte[] bytes;
        try
        {
            bytes = await RequireSupplier(SupplierId)
                .Download(http, _account, lookup, candidate, cancellation)
                .ConfigureAwait(false);
        }
        catch (SubtitleException error) when (error.Reason == SubtitleFailure.Format)
        {
            await policy.Record(request, RequestOutcome.Unusable).ConfigureAwait(false);
            throw;
        }
        Answered(SubtitleFailure.None);
        await policy.Record(request, RequestOutcome.Answered).ConfigureAwait(false);
        await lookup.Validate(cancellation).ConfigureAwait(false);
        var created = await SubtitleFile
            .Publish(target.Path, bytes, cancellation)
            .ConfigureAwait(false);
        lock (_requestSync)
            foreach (var (job, path) in _failedSaves)
                if (string.Equals(path, target.Path, StringComparison.OrdinalIgnoreCase))
                    _failedSaves.Remove(job);
        // Publication has committed; cancellation must not discard ownership of its file.
        await Record(
                target,
                created,
                CancellationToken.None,
                created ? SupplierId + ":" + candidate.Reference : null
            )
            .ConfigureAwait(false);
        return created;
    }

    internal async Task Find(SubtitleScope scope, int guesses, IReadOnlySet<long>? entries = null)
    {
        if (!CanFind)
            return;
        // Stop ends Find's own work too, so a batch the person stopped is
        // never accepted, also when Stop comes while Find waits for the
        // operation. The stop is its own source, so a configuration change
        // that also arrives never hides it.
        var stop = new CancellationTokenSource();
        lock (_requestSync)
            _finding = stop;
        var requests = CancellationToken.None;
        CancellationTokenSource? work = null;
        var taken = false;
        try
        {
            using (
                var waiting = CancellationTokenSource.CreateLinkedTokenSource(
                    _lifetime.Token,
                    stop.Token
                )
            )
                await TakeForPerson(waiting.Token).ConfigureAwait(false);
            taken = true;
            if (!CanFind)
                return;
            stop.Token.ThrowIfCancellationRequested();
            ResetSaveWarnings();
            lock (_requestSync)
                requests = _requests.Token;
            work = CancellationTokenSource.CreateLinkedTokenSource(requests, stop.Token);
            var cancellation = work.Token;
            var targets = await Primary(cancellation, entries).ConfigureAwait(false);
            var command = DateTimeOffset.UtcNow.UtcTicks;
            var accepted = await Run(
                    connection =>
                    {
                        var paths = new HashSet<string>(StringComparer.Ordinal);
                        var searchable = Searchable(
                            connection,
                            History(connection),
                            targets,
                            scope
                        );
                        foreach (var first in searchable)
                            if (
                                Accept(
                                    connection,
                                    first with
                                    {
                                        Fresh =
                                            scope == SubtitleScope.New
                                                ? null
                                                : new(
                                                    SearchCount(
                                                        first.Videos[0].FinalPath,
                                                        first.Language
                                                    ),
                                                    command
                                                ),
                                    },
                                    true,
                                    guesses
                                )
                            )
                                paths.Add(first.Path);
                        return paths;
                    },
                    cancellation
                )
                .ConfigureAwait(false);
            _batch.Clear();
            foreach (var target in targets.Where(target => accepted.Contains(target.Path)))
                _batch[target.Path] = target.Videos[0].EntryId;
            BatchId++;
            Found = 0;
            FindTotal = _batch.Values.Distinct().Count();
            await RefreshCounts().ConfigureAwait(false);
            // A Stop after the batch was accepted found no run to stop.
            // RefreshCounts has started the run, so it stops now. The stop
            // saves once Find releases the operation gate, so it is not
            // awaited here; the run keeps it as Stopped.
            if (stop.IsCancellationRequested)
            {
                lock (_requestSync)
                {
                    _ = _manualWork?.Stop();
                }
            }
        }
        catch (OperationCanceledException)
            when (
                requests.IsCancellationRequested
                && !stop.IsCancellationRequested
                && !_closing
            )
        {
            // A configuration, engine or network change cancelled the request
            // token. Finishing on the old configuration could download for
            // languages or a supplier the person just changed, so Find stops
            // and says so. The person's own Stop stays silent.
            throw new FindInterruptedException();
        }
        finally
        {
            lock (_requestSync)
            {
                if (_finding == stop)
                {
                    _finding = null;
                }
            }
            work?.Dispose();
            stop.Dispose();
            if (taken)
                ReleaseForPerson();
        }
    }

    internal Task StopFinding()
    {
        lock (_requestSync)
        {
            _finding?.Cancel();
            return _manualWork?.Stop() ?? Task.CompletedTask;
        }
    }
}
