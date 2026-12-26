using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Syno.TinyTorrent.Shared;
using Syno.TinyTorrent.Shared.Storage;

namespace Syno.TinyTorrent.Subtitles;

internal sealed partial class Acquisition
{
    private async Task Load()
    {
        var settings = await Run(
                connection =>
                {
                    CancelAutomatic(connection);
                    MakeDue(connection, SubtitleOutcome.Unavailable);
                    using var command = connection.CreateCommand();
                    command.CommandText =
                        "SELECT enabled,supplier,username,secret,languages,extras FROM subtitle_settings WHERE singleton=1;";
                    using var reader = command.ExecuteReader();
                    if (!reader.Read())
                        return null;
                    var enabled = reader[0] is long flag && flag == 1;
                    var repairEnabled = !Equals(reader[0], enabled ? 1L : 0L);
                    var extras = reader[5] is long count
                        ? (int)Math.Clamp(count, 0, MaximumExtras)
                        : 1;
                    var repairExtras = !Equals(reader[5], (long)extras);
                    var secret = string.Empty;
                    var repairSecret = false;
                    if (!reader.IsDBNull(3))
                    {
                        if (reader[3] is byte[] encrypted)
                        {
                            try
                            {
                                secret = Credentials.Unprotect(encrypted);
                            }
                            catch (CryptographicException)
                            {
                                repairSecret = true;
                            }
                        }
                        else
                            repairSecret = true;
                    }
                    // A user name without a readable password keeps the user
                    // name and waits for the password, because a failed
                    // sign-in never falls back to anonymous use. A key
                    // supplier has no user name, so a saved one is ignored
                    // and the key kept.
                    var supplierId = (SubtitleSupplier)reader.GetInt32(1);
                    var username = reader.GetString(2);
                    var password = GetSupplier(supplierId)?.Access == Access.Password;
                    Account account =
                        password && username.Length > 0
                            ? secret.Length > 0
                                ? new Account.SignedIn(supplierId, username, secret)
                                : new Account.PasswordNeeded(supplierId, username)
                        : secret.Length > 0 ? new Account.OwnKey(supplierId, secret)
                        : new Account.BuiltIn(supplierId);
                    var repairLanguages = false;
                    string[] languages;
                    try
                    {
                        var saved = JsonSerializer.Deserialize<string?[]>(reader.GetString(4));
                        languages =
                            saved
                                ?.OfType<string>()
                                .Where(value => !string.IsNullOrWhiteSpace(value))
                                .Distinct(StringComparer.OrdinalIgnoreCase)
                                .ToArray()
                            ?? [];
                        repairLanguages = saved is null || !saved.SequenceEqual(languages);
                    }
                    catch (JsonException)
                    {
                        languages = [];
                        repairLanguages = true;
                    }
                    reader.Close();
                    if (repairEnabled || repairSecret || repairLanguages || repairExtras)
                        Execute(
                            connection,
                            """
                            UPDATE subtitle_settings SET enabled=$enabled,secret=CASE WHEN $secret THEN NULL ELSE secret END,
                                languages=CASE WHEN $languages THEN $values ELSE languages END,
                                extras=$extras WHERE singleton=1;
                            """,
                            ("$enabled", enabled),
                            ("$secret", repairSecret),
                            ("$languages", repairLanguages),
                            ("$values", JsonSerializer.Serialize(languages)),
                            ("$extras", extras)
                        );
                    return new
                    {
                        Enabled = enabled,
                        Extras = extras,
                        Account = account,
                        Languages = languages,
                    };
                },
                _lifetime.Token
            )
            .ConfigureAwait(false);
        if (settings is null)
            return;
        Enabled = settings.Enabled;
        Extras = settings.Extras;
        _account = settings.Account;
        Languages = settings.Languages;
        await RefreshAllowance().ConfigureAwait(false);
    }

    private async Task RefreshAllowance() =>
        _allowance = Supplier is { } supplier
            ? await supplier.Allowance(_account).ConfigureAwait(false)
            : new();

    private Rerun? _reconciliation;

    internal Task Reconcile()
    {
        lock (_requestSync)
        {
            if (_closing || !_connected)
                return Task.CompletedTask;
            return (_reconciliation ??= new(ReconcilePass)).Request();
        }
    }

    private async Task ReconcileInBackground()
    {
        try
        {
            await Reconcile().ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (_closing) { }
        catch (Exception error)
        {
            Log(error);
        }
    }

    private async Task ReconcilePass()
    {
        await ReconcileOnce().ConfigureAwait(false);
        // A reconciliation can follow a move of a displayed movie, so the
        // displayed movies are checked after it too.
        lock (_requestSync)
        {
            QueueInspect();
        }
    }

    private async Task ReconcileOnce()
    {
        if (_disposed || !_connected)
            return;
        await _operation.WaitAsync(_lifetime.Token).ConfigureAwait(false);
        try
        {
            if (!_connected)
                return;
            CancellationToken cancellation;
            lock (_requestSync)
                cancellation = _requests.Token;
            await DeleteAccepted().ConfigureAwait(false);
            var targets = await Targets(cancellation).ConfigureAwait(false);
            var index = new TargetIndex(targets);
            await ReconcileJobs(index, cancellation).ConfigureAwait(false);
            await ReconcileFiles(index, cancellation).ConfigureAwait(false);
            var stopped = false;
            try
            {
                await Discover(cancellation).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
            {
                // Stopping the scan also stops the completion searches it
                // precedes, so no subtitle is downloaded beside a bundled one.
                stopped = true;
            }
            var eligible = targets
                .Where(Eligible)
                .SelectMany(target =>
                    target.Videos.Select(video => (target.Language, video.Origin, video.Index))
                )
                .ToHashSet();
            var reconciled = await Run(
                    connection =>
                    {
                        if (!_connected)
                            return false;
                        Execute(connection, Database.Cleanup);
                        // Work stopped by a folder that refused its file tries again.
                        if (_saveFailed)
                            MakeDue(connection, SubtitleOutcome.Unavailable);
                        var stale = new HashSet<string>(StringComparer.Ordinal);
                        foreach (var target in targets)
                        {
                            if (target.Rank != 1 || !Eligible(target))
                                continue;
                            var current = Current(connection, target.Videos);
                            // A manual job advances to its hash stage whatever the
                            // automatic switch says.
                            if (current)
                                Advance(connection, target);
                            if (!Enabled || stopped || !target.JustFinished)
                                continue;
                            // A movie that moved after the snapshot leaves its
                            // torrent undecided for the reconciliation the move
                            // causes.
                            if (
                                !current
                                || (
                                    !Recorded(connection, target)
                                    && !Accept(connection, target, false, 1 + Extras)
                                )
                            )
                                stale.UnionWith(
                                    target
                                        .Videos.Where(video => video.JustFinished)
                                        .Select(video => video.Origin)
                                );
                        }
                        Decide(connection, targets, stale);
                        CancelUnserved(connection, eligible);
                        return true;
                    },
                    cancellation
                )
                .ConfigureAwait(false);
            await RefreshCounts().ConfigureAwait(false);
            _databaseFailure = null;
            if (reconciled)
                _saveFailed = false;
        }
        catch (OperationCanceledException)
        {
            System.Diagnostics.Debug.WriteLine("Subtitle membership reconciliation cancelled.");
        }
        catch (SqliteException) { }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _saveFailed = true;
        }
        finally
        {
            _operation.Release();
            Notify();
        }
        Wake();
    }

    private static void AssociateOutput(SqliteConnection connection, Target target)
    {
        if (target.IsAmbiguous)
            return;
        foreach (var video in target.Videos)
            Execute(
                connection,
                """
                INSERT INTO subtitle_output_sources(path,language,origin,file_index,movie_path)
                SELECT $path,$language,f.origin,f.file_index,l.path FROM collected_files f
                JOIN locations l USING(entry_id)
                WHERE f.origin=$origin AND f.file_index=$index AND f.entry_id=$entry
                    AND l.path=$movie COLLATE PATH
                ON CONFLICT(path,language,origin,file_index) DO UPDATE SET movie_path=excluded.movie_path;
                """,
                ("$path", target.Path),
                ("$language", target.Language),
                ("$origin", video.Origin),
                ("$index", video.Index),
                ("$movie", video.FinalPath),
                ("$entry", video.EntryId)
            );
    }

    // Unlike AssociateOutput, records the association without checking that the
    // video is still at that location.
    private static void Associate(
        SqliteConnection connection,
        string path,
        string language,
        Video video
    ) =>
        Execute(
            connection,
            """
            INSERT INTO subtitle_output_sources(path,language,origin,file_index,movie_path)
            VALUES($path,$language,$origin,$index,$movie)
            ON CONFLICT(path,language,origin,file_index) DO UPDATE SET movie_path=excluded.movie_path;
            """,
            ("$path", path),
            ("$language", language),
            ("$origin", video.Origin),
            ("$index", video.Index),
            ("$movie", video.FinalPath)
        );

    // Makes each finished torrent in the snapshot known, eligible or not, so
    // its completion search is decided once: switching on, adding a language
    // or reopening later searches nothing for it. A finished torrent without
    // videos has nothing to search. A torrent that completed without
    // downloading, because its data was already on disk, gets no search, so
    // adding many such torrents does not start a search for each. Stale
    // torrents stay undecided.
    private static void Decide(
        SqliteConnection connection,
        Target[] targets,
        IReadOnlySet<string> stale
    )
    {
        foreach (
            var origin in targets
                .SelectMany(target => target.Videos)
                .Where(video => video.JustFinished && !stale.Contains(video.Origin))
                .Select(video => video.Origin)
                .Distinct()
        )
            Execute(
                connection,
                "INSERT OR IGNORE INTO known_torrents SELECT origin FROM new_origins WHERE origin=$origin;",
                ("$origin", origin)
            );
        Execute(
            connection,
            $"""
            INSERT OR IGNORE INTO known_torrents SELECT origin FROM ({Finished}) finished
            WHERE NOT EXISTS(SELECT 1 FROM collected_files c WHERE c.origin=finished.origin AND c.kind=$video);
            INSERT OR IGNORE INTO known_torrents {Completed} AND r.downloaded=0;
            DELETE FROM new_origins WHERE origin IN (SELECT origin FROM known_torrents);
            """,
            ("$video", (int)FileKind.Video)
        );
    }

    private async Task<bool> Record(
        Target target,
        bool created,
        CancellationToken cancellation,
        string? reference = null
    )
    {
        var subtitled = WithSubtitles;
        var recorded = await Run(
                connection =>
                {
                    if (
                        !created
                        && !Current(connection, target.Videos.Where(video => video.Eligible))
                    )
                        return false;
                    Execute(
                        connection,
                        """
                        INSERT INTO subtitle_outputs(path,language,created,reference) VALUES($path,$language,$created,$reference)
                        ON CONFLICT(path,language) DO UPDATE SET created=MAX(created,excluded.created),
                            reference=CASE WHEN excluded.created THEN COALESCE(excluded.reference,reference) ELSE reference END;
                        """,
                        ("$path", target.Path),
                        ("$language", target.Language),
                        ("$created", created),
                        ("$reference", reference)
                    );
                    if (created)
                        foreach (var video in target.Videos)
                            Associate(connection, target.Path, target.Language, video);
                    else
                        AssociateOutput(connection, target);
                    // Only a movie that left while its subtitle downloaded
                    // leaves a record that belongs to nothing. Cleanup reads
                    // the whole library, so other subtitles do not pay for it.
                    if (!target.Videos.All(video => Current(connection, (Video[])[video])))
                    {
                        Execute(connection, Database.Cleanup);
                    }
                    subtitled = Subtitled(connection);
                    return true;
                },
                cancellation
            )
            .ConfigureAwait(false);
        if (recorded)
        {
            WithSubtitles = subtitled;
            LanguagesChanged?.Invoke(this, EventArgs.Empty);
        }
        return recorded;
    }

    private static bool Recorded(SqliteConnection connection, Target target)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT 1 FROM subtitle_outputs o JOIN subtitle_output_sources s USING(path,language)
            WHERE o.language=$language AND ($first OR o.path=$path COLLATE PATH)
                AND s.origin=$origin AND s.file_index=$index AND s.movie_path=$movie COLLATE PATH LIMIT 1;
            """;
        command.Parameters.AddWithValue("$path", target.Path);
        command.Parameters.AddWithValue("$language", target.Language);
        command.Parameters.AddWithValue("$first", target.Rank == 1);
        command.Parameters.Add("$origin", SqliteType.Text);
        command.Parameters.Add("$index", SqliteType.Integer);
        command.Parameters.Add("$movie", SqliteType.Text);
        foreach (var video in target.Videos)
        {
            command.Parameters["$origin"].Value = video.Origin;
            command.Parameters["$index"].Value = video.Index;
            command.Parameters["$movie"].Value = video.FinalPath;
            if (command.ExecuteScalar() is not null)
                return true;
        }
        return false;
    }

    // Reads again what depends on the files, the settings and the jobs. A job
    // changes only its own part, which RefreshWork and Record read.
    private async Task RefreshCounts()
    {
        var movies = _batch.Values.ToHashSet();
        var targets =
            movies.Count == 0
                ? []
                : await Primary(_lifetime.Token, movies).ConfigureAwait(false);
        _batchPaths = targets
            .Select(target => target.Path)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var subtitled = await Run(Subtitled, _lifetime.Token).ConfigureAwait(false);
        if (WithSubtitles != subtitled)
        {
            WithSubtitles = subtitled;
            LanguagesChanged?.Invoke(this, EventArgs.Empty);
        }
        await RefreshWork().ConfigureAwait(false);
        Notify();
    }

    // The finished movies that have a subtitle. CROSS JOIN starts from the
    // recorded subtitles and finds the movie of each by its key.
    private static int Subtitled(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT DISTINCT f.entry_id FROM subtitle_output_sources s
            CROSS JOIN source_files f USING(origin,file_index)
            CROSS JOIN locations l USING(entry_id)
            WHERE l.path=s.movie_path AND EXISTS(SELECT 1 FROM collected_files c
                WHERE c.origin=f.origin AND c.file_index=f.file_index);
            """;
        var entries = new List<long>();
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                entries.Add(reader.GetInt64(0));
            }
        }
        command.Parameters.AddWithValue("$video", (int)FileKind.Video);
        var count = 0;
        foreach (var list in Lists(entries))
        {
            command.CommandText =
                $"SELECT COUNT(*) FROM current_files WHERE entry_id IN ({list}) AND kind=$video AND complete=1;";
            count += Convert.ToInt32(command.ExecuteScalar());
        }
        return count;
    }

    private static void Execute(
        SqliteConnection connection,
        string sql,
        params (string Name, object? Value)[] values
    )
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var value in values)
            command.Parameters.AddWithValue(value.Name, value.Value ?? DBNull.Value);
        command.ExecuteNonQuery();
    }

    private void ReportFile(string path, SubtitleFailure reason) =>
        FileFailed?.Invoke(this, new(path, reason));
}
