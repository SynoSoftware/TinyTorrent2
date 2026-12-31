using System.Text.Json;
using Microsoft.Data.Sqlite;
using Syno.TinyTorrent.Shared.Storage;

namespace Syno.TinyTorrent.Subtitles;

// The life of a job: every statement that changes a row of subtitle_jobs. The
// one exception is Database.Cleanup, which deletes a job when none of the files
// it was accepted for is left.
internal sealed partial class Acquisition
{
    // A job is active while it still has to search: pending, or waiting until
    // its supplier can serve it. ActiveOutcomes is the same list in SQL, whose
    // statements bind $pending, $unavailable and $blocked.
    private static bool IsActive(SubtitleOutcome outcome) =>
        outcome is SubtitleOutcome.Pending or SubtitleOutcome.Unavailable or SubtitleOutcome.Blocked;

    private const string ActiveOutcomes = "($pending,$unavailable,$blocked)";

    // Reconcile decides which automatic jobs exist, so the worker only checks
    // the switch before running them.
    private const string Due = "outcome=$pending AND (manual=1 OR $automatic)";

    private bool Accept(SqliteConnection connection, Target target, bool manual, int guesses)
    {
        if (!Eligible(target) || !Current(connection, target.Videos.Where(video => video.Eligible)))
            return false;
        // Automatic work replaces an automatic job an earlier search left and a
        // stopped manual job; a manual job that ran keeps its result.
        Execute(
            connection,
            """
            INSERT INTO subtitle_jobs(path,language,stage,outcome,manual,guesses,fresh)
            VALUES($path,$language,$stage,$pending,$manual,$guesses,$fresh)
            ON CONFLICT(path,language) DO UPDATE SET stage=excluded.stage,outcome=excluded.outcome,
                retry_at=0,manual=excluded.manual,guesses=excluded.guesses,fresh=excluded.fresh,
                reference=NULL
                WHERE $manual OR subtitle_jobs.manual=0 OR subtitle_jobs.outcome=$cancelled;
            """,
            ("$path", target.Path),
            ("$language", target.Language),
            ("$stage", (int)Stage(target)),
            ("$pending", (int)SubtitleOutcome.Pending),
            ("$manual", manual),
            ("$guesses", guesses),
            ("$fresh", target.Fresh is null ? null : JsonSerializer.Serialize(target.Fresh)),
            ("$cancelled", (int)SubtitleOutcome.Cancelled)
        );
        AssociateJob(connection, target);
        return true;
    }

    private static void AssociateJob(SqliteConnection connection, Target target)
    {
        foreach (var video in target.Videos)
            Execute(
                connection,
                """
                INSERT OR IGNORE INTO subtitle_job_sources(path,language,origin,file_index)
                SELECT $path,$language,f.origin,f.file_index FROM collected_files f
                JOIN locations l USING(entry_id)
                WHERE f.origin=$origin AND f.file_index=$index AND f.entry_id=$entry
                    AND l.path=$movie COLLATE PATH;
                """,
                ("$path", target.Path),
                ("$language", target.Language),
                ("$origin", video.Origin),
                ("$index", video.Index),
                ("$movie", video.FinalPath),
                ("$entry", video.EntryId)
            );
    }

    // The accepted jobs that are not finished, in the order the worker takes the
    // due ones. Extra guesses spend the supplier's allowance only after every
    // due rank 1 subtitle.
    private PendingJob[] Waiting(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT path,language,manual,retry_at FROM subtitle_jobs WHERE {Due};";
        command.Parameters.AddWithValue("$automatic", Enabled);
        command.Parameters.AddWithValue("$pending", (int)SubtitleOutcome.Pending);
        using var reader = command.ExecuteReader();
        var jobs = new List<PendingJob>();
        while (reader.Read())
        {
            var job = new Job(reader.GetString(0), reader.GetString(1), reader.GetBoolean(2));
            if (Accepted(job.Path, job.Language, job.Manual) is not null)
            {
                jobs.Add(new(job, reader.GetInt64(3)));
            }
        }
        return jobs
            .OrderBy(job => SubtitleFile.Rank(job.Job.Path, job.Job.Language))
            .ThenBy(job => job.RetryAt)
            .ThenBy(job => job.Job.Path, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    // The job with its movies, or null while no movie can use its subtitle.
    private Target? LoadJob(SqliteConnection connection, Job job)
    {
        if (TargetAt(connection, job.Path, job.Language) is not { } target || !Eligible(target))
        {
            return null;
        }
        using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT guesses,reference,match,fresh FROM subtitle_jobs WHERE path=$path AND language=$language;";
        command.Parameters.AddWithValue("$path", job.Path);
        command.Parameters.AddWithValue("$language", job.Language);
        using var reader = command.ExecuteReader();
        if (!reader.Read())
        {
            return null;
        }
        return target with
        {
            Manual = job.Manual,
            Guesses = reader.GetInt32(0),
            Reference = reader.IsDBNull(1) ? null : reader.GetString(1),
            Match = reader.IsDBNull(2) ? null : (SubtitleMatch)reader.GetInt32(2),
            Fresh = reader.IsDBNull(3)
                ? null
                : JsonSerializer.Deserialize<SearchIntent>(reader.GetString(3)),
        };
    }

    // The stage the job searches at. Without a hash search it follows the
    // movie; with one it stays where Accept and Advance put it.
    private SubtitleStage RefreshStage(SqliteConnection connection, Target target)
    {
        if (Supplier?.SupportsHash != true)
            Execute(
                connection,
                "UPDATE subtitle_jobs SET stage=$stage WHERE path=$path AND language=$language;",
                ("$stage", (int)Stage(target)),
                ("$path", target.Path),
                ("$language", target.Language)
            );
        using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT stage FROM subtitle_jobs WHERE path=$path AND language=$language;";
        command.Parameters.AddWithValue("$path", target.Path);
        command.Parameters.AddWithValue("$language", target.Language);
        return (SubtitleStage)Convert.ToInt32(command.ExecuteScalar());
    }

    // Gives the job the subtitle its movie's search chose, which it downloads
    // without searching again.
    private void Hold(SqliteConnection connection, Target target, SubtitleCandidate candidate) =>
        Execute(
            connection,
            "UPDATE subtitle_jobs SET reference=$reference,match=$match,outcome=$pending,retry_at=0 WHERE path=$path AND language=$language;",
            ("$reference", SupplierId + ":" + candidate.Reference),
            ("$match", (int)(candidate.Exact ? SubtitleMatch.Exact : SubtitleMatch.Likely)),
            ("$pending", (int)SubtitleOutcome.Pending),
            ("$path", target.Path),
            ("$language", target.Language)
        );

    // The attempt ended without an answer for the movie: the job failed, or it
    // waits for a time, the supplier's setup, a folder or the search protection.
    private Task SetOutcome(
        Target target,
        SubtitleOutcome outcome,
        DateTimeOffset? retry,
        CancellationToken cancellation
    ) =>
        Run(
            connection =>
            {
                if (outcome == SubtitleOutcome.Pending && retry is null)
                    retry = DateTimeOffset.UtcNow.AddMinutes(1);
                var intent = IsActive(outcome) ? target.Fresh : null;
                Execute(
                    connection,
                    """
                    UPDATE subtitle_jobs SET outcome=$outcome,retry_at=$retry,fresh=$fresh
                    WHERE path=$path AND language=$language;
                    """,
                    ("$outcome", (int)outcome),
                    ("$retry", retry?.ToUnixTimeSeconds() ?? 0),
                    ("$fresh", intent is null ? null : JsonSerializer.Serialize(intent)),
                    ("$path", target.Path),
                    ("$language", target.Language)
                );
                return true;
            },
            cancellation
        );

    // The supplier answered, and no subtitle fits the movie.
    private Task RecordNoMatch(Target target, CancellationToken cancellation) =>
        Run(
            connection =>
            {
                Execute(
                    connection,
                    """
                    UPDATE subtitle_jobs SET outcome=$outcome,retry_at=0,fresh=NULL,match=$none
                    WHERE path=$path AND language=$language;
                    """,
                    ("$outcome", (int)SubtitleOutcome.NoMatch),
                    ("$none", (int)SubtitleMatch.None),
                    ("$path", target.Path),
                    ("$language", target.Language)
                );
                Advance(connection, target);
                return true;
            },
            cancellation
        );

    // Searches a requested job without a match once more when its movie reaches
    // the next stage.
    private void Advance(SqliteConnection connection, Target target)
    {
        if (Stage(target) == SubtitleStage.Release)
            return;
        Execute(
            connection,
            """
            UPDATE subtitle_jobs SET stage=$next,outcome=$pending,retry_at=0
            WHERE path=$path AND language=$language AND stage=$previous AND outcome=$nomatch
                AND manual=1;
            """,
            ("$pending", (int)SubtitleOutcome.Pending),
            ("$nomatch", (int)SubtitleOutcome.NoMatch),
            ("$path", target.Path),
            ("$language", target.Language),
            ("$next", (int)SubtitleStage.Complete),
            ("$previous", (int)SubtitleStage.Release)
        );
    }

    private Task Complete(Target target, SubtitleMatch? match = null) =>
        Run(
            connection =>
            {
                Complete(connection, target, match);
                return true;
            },
            CancellationToken.None
        );

    // The movie has its subtitle. A job deleted meanwhile stays deleted.
    private static void Complete(
        SqliteConnection connection,
        Target target,
        SubtitleMatch? match = null
    ) =>
        Execute(
            connection,
            "UPDATE subtitle_jobs SET outcome=$complete,reference=NULL,fresh=NULL,match=COALESCE($match,match) WHERE path=$path AND language=$language;",
            ("$complete", (int)SubtitleOutcome.Complete),
            ("$match", match is null ? null : (int)match),
            ("$path", target.Path),
            ("$language", target.Language)
        );

    // Completes the movie whose subtitle the person chose, with or without a job
    // before. The choice counts as a likely match, but it does not replace the
    // exact match of an earlier search.
    private void CompleteChoice(SqliteConnection connection, Target target)
    {
        Execute(
            connection,
            """
            INSERT INTO subtitle_jobs(path,language,stage,outcome,manual,match)
            VALUES($path,$language,$stage,$complete,1,$likely)
            ON CONFLICT(path,language) DO UPDATE SET
                match=CASE WHEN match=$exact THEN match ELSE excluded.match END;
            """,
            ("$path", target.Path),
            ("$language", target.Language),
            ("$stage", (int)Stage(target)),
            ("$complete", (int)SubtitleOutcome.Complete),
            ("$likely", (int)SubtitleMatch.Likely),
            ("$exact", (int)SubtitleMatch.Exact)
        );
        Complete(connection, target);
        AssociateJob(connection, target);
    }

    // Makes every job with this active outcome due now: Pending jobs wait for
    // their retry time, Unavailable ones for the supplier's setup or a folder
    // that refused the file, and Blocked ones for the search protection.
    private static void MakeDue(SqliteConnection connection, SubtitleOutcome outcome) =>
        Execute(
            connection,
            "UPDATE subtitle_jobs SET outcome=$pending,retry_at=0 WHERE outcome=$outcome;",
            ("$pending", (int)SubtitleOutcome.Pending),
            ("$outcome", (int)outcome)
        );

    // Another account keeps the accepted jobs and tries the waiting ones again.
    // A command to search again ends with the account it was given for.
    private void ChangeAccount(SqliteConnection connection, SubtitleSupplier supplierId)
    {
        MakeDue(connection, SubtitleOutcome.Unavailable);
        Execute(connection, "UPDATE subtitle_jobs SET fresh=NULL WHERE fresh IS NOT NULL;");
        if (supplierId != SupplierId)
        {
            DropReferences(connection);
        }
        MakeDue(connection, SubtitleOutcome.Blocked);
        MakeDue(connection, SubtitleOutcome.Pending);
    }

    // References cannot cross suppliers; extra jobs only download their
    // reference, while the first job can search again.
    private static void DropReferences(SqliteConnection connection)
    {
        using var references = connection.CreateCommand();
        references.CommandText =
            "SELECT path,language FROM subtitle_jobs WHERE reference IS NOT NULL;";
        var extras = new List<(string Path, string Language)>();
        using (var reader = references.ExecuteReader())
        {
            while (reader.Read())
            {
                var path = reader.GetString(0);
                var language = reader.GetString(1);
                if (SubtitleFile.Rank(path, language) > 1)
                {
                    extras.Add((path, language));
                }
            }
        }
        foreach (var extra in extras)
            Cancel(connection, language: extra.Language, path: extra.Path);
        Execute(
            connection,
            "UPDATE subtitle_jobs SET reference=NULL WHERE reference IS NOT NULL;"
        );
    }

    // Automatic work ends when the person switches it off. A completion search
    // also ends with the window that accepted it, so reopening never starts a
    // backlog of searches.
    private static void CancelAutomatic(SqliteConnection connection) =>
        Cancel(connection, manual: false);

    // Ends the jobs in the languages that the person no longer wants.
    private static void CancelLanguages(SqliteConnection connection, string[] wanted)
    {
        using var jobs = connection.CreateCommand();
        jobs.CommandText = "SELECT DISTINCT language FROM subtitle_jobs;";
        var obsolete = new List<string>();
        using (var reader = jobs.ExecuteReader())
            while (reader.Read())
                if (!wanted.Contains(reader.GetString(0), StringComparer.OrdinalIgnoreCase))
                    obsolete.Add(reader.GetString(0));
        foreach (var language in obsolete)
            Cancel(connection, language: language);
    }

    // Ends the jobs whose subtitle none of the served videos can use. A job
    // stays while a torrent it was accepted for still has to report its files.
    private static void CancelUnserved(
        SqliteConnection connection,
        IReadOnlySet<(string Language, string Origin, int Index)> served
    )
    {
        using var jobs = connection.CreateCommand();
        jobs.CommandText = """
            SELECT j.path,j.language,s.origin,s.file_index FROM subtitle_jobs j
            JOIN subtitle_job_sources s USING(path,language) WHERE NOT EXISTS (
                SELECT 1 FROM subtitle_job_sources s JOIN pending_origins p USING(origin)
                WHERE s.path=j.path AND s.language=j.language);
            """;
        var associations = new List<(string Path, string Language, string Origin, int Index)>();
        using (var reader = jobs.ExecuteReader())
            while (reader.Read())
                associations.Add(
                    (
                        reader.GetString(0),
                        reader.GetString(1),
                        reader.GetString(2),
                        reader.GetInt32(3)
                    )
                );
        foreach (var group in associations.GroupBy(item => (item.Path, item.Language)))
            if (
                !group.Any(source =>
                    served.Contains((source.Language, source.Origin, source.Index))
                )
            )
                Cancel(connection, language: group.Key.Language, path: group.Key.Path);
    }

    // Ends the jobs of a run that the person stopped.
    private static void Cancel(SqliteConnection connection, IEnumerable<Job> jobs)
    {
        foreach (var job in jobs)
            Cancel(connection, job.Manual, job.Language, job.Path);
    }

    // Cancellation retains search history and the decision not to revive automatic
    // work; a torrent's completion search can still take over a cancelled manual job.
    private static void Cancel(
        SqliteConnection connection,
        bool? manual = null,
        string? language = null,
        string? path = null
    ) =>
        Execute(
            connection,
            $"""
            UPDATE subtitle_jobs SET outcome=$cancelled,retry_at=0
            WHERE outcome IN {ActiveOutcomes} AND ($manual IS NULL OR manual=$manual)
                AND ($language IS NULL OR language=$language) AND ($path IS NULL OR path=$path);
            """,
            ("$pending", (int)SubtitleOutcome.Pending),
            ("$unavailable", (int)SubtitleOutcome.Unavailable),
            ("$cancelled", (int)SubtitleOutcome.Cancelled),
            ("$blocked", (int)SubtitleOutcome.Blocked),
            ("$manual", manual),
            ("$language", language),
            ("$path", path)
        );

    // Moves the jobs with their movies. At a movie's new location, a requested
    // job that is still active replaces an automatic or an ended one.
    private async Task ReconcileJobs(TargetIndex targets, CancellationToken cancellation)
    {
        var transfers = await Run(
                connection =>
                {
                    using var command = connection.CreateCommand();
                    command.CommandText =
                        "SELECT path,language,origin,file_index FROM subtitle_job_sources;";
                    var sources =
                        new List<(string Path, string Language, string Origin, int Index)>();
                    using (var reader = command.ExecuteReader())
                        while (reader.Read())
                            sources.Add(
                                (
                                    reader.GetString(0),
                                    reader.GetString(1),
                                    reader.GetString(2),
                                    reader.GetInt32(3)
                                )
                            );
                    var moved =
                        new List<(string Previous, string Path, string Language, long EntryId)>();
                    foreach (var source in sources)
                    {
                        var target = targets.Find(
                            source.Language,
                            SubtitleFile.Rank(source.Path, source.Language),
                            source.Origin,
                            source.Index
                        );
                        if (
                            target is null
                            || target.IsAmbiguous
                            || StringComparer.OrdinalIgnoreCase.Equals(source.Path, target.Path)
                            || !Current(connection, target.Videos)
                        )
                            continue;
                        Execute(
                            connection,
                            $"""
                            UPDATE subtitle_jobs AS destination
                            SET match=CASE WHEN previous.match=$exact THEN $exact
                                ELSE COALESCE(destination.match,previous.match) END
                            FROM subtitle_jobs AS previous
                            WHERE destination.path=$new AND destination.language=$language
                                AND previous.path=$old AND previous.language=$language
                                AND destination.reference IS NULL;
                            INSERT INTO subtitle_jobs(path,language,stage,outcome,retry_at,manual,guesses,match,reference,fresh)
                            SELECT $new,language,stage,outcome,retry_at,manual,guesses,match,reference,fresh
                            FROM subtitle_jobs WHERE path=$old AND language=$language
                            ON CONFLICT(path,language) DO UPDATE SET stage=excluded.stage,outcome=excluded.outcome,
                                retry_at=excluded.retry_at,manual=excluded.manual,
                                guesses=excluded.guesses,reference=excluded.reference,fresh=excluded.fresh,
                                match=CASE WHEN excluded.reference IS NOT NULL THEN excluded.match ELSE subtitle_jobs.match END
                            WHERE excluded.manual=1 AND excluded.outcome IN {ActiveOutcomes}
                                AND (subtitle_jobs.manual=0 OR subtitle_jobs.outcome NOT IN {ActiveOutcomes});
                            """,
                            ("$new", target.Path),
                            ("$old", source.Path),
                            ("$language", source.Language),
                            ("$pending", (int)SubtitleOutcome.Pending),
                            ("$unavailable", (int)SubtitleOutcome.Unavailable),
                            ("$blocked", (int)SubtitleOutcome.Blocked),
                            ("$exact", (int)SubtitleMatch.Exact)
                        );
                        AssociateJob(connection, target);
                        Execute(
                            connection,
                            """
                            DELETE FROM subtitle_job_sources WHERE path=$path AND language=$language
                                AND origin=$origin AND file_index=$index;
                            """,
                            ("$path", source.Path),
                            ("$language", source.Language),
                            ("$origin", source.Origin),
                            ("$index", source.Index)
                        );
                        moved.Add(
                            (source.Path, target.Path, source.Language, target.Videos[0].EntryId)
                        );
                    }
                    if (moved.Count > 0)
                        Execute(connection, Database.Cleanup);
                    return moved;
                },
                cancellation
            )
            .ConfigureAwait(false);
        lock (_requestSync)
            foreach (var run in new[] { _manualWork, _automaticWork })
            {
                if (run is null || run.Ended)
                    continue;
                foreach (var job in run.Jobs.ToArray())
                {
                    var destinations = transfers
                        .Where(transfer =>
                            transfer.Language == job.Language
                            && StringComparer.OrdinalIgnoreCase.Equals(transfer.Previous, job.Path)
                        )
                        .ToArray();
                    if (destinations.Length == 0)
                        continue;
                    foreach (var destination in destinations)
                        run.Jobs.Add(job with { Path = destination.Path });
                    if (targets.Find(job.Language, job.Path) is null)
                        run.Jobs.Remove(job);
                }
            }
        foreach (var transfer in transfers)
            if (_batch.ContainsKey(transfer.Previous))
                _batch[transfer.Path] = transfer.EntryId;
        foreach (var previous in transfers.Select(transfer => transfer.Previous).Distinct())
            if (!targets.Contains(previous))
                _batch.Remove(previous);
    }

    private sealed record Job(string Path, string Language, bool Manual);

    private sealed record PendingJob(Job Job, long RetryAt);
}
