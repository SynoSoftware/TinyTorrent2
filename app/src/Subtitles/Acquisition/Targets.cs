using System.Text.Json;
using Microsoft.Data.Sqlite;
using Syno.TinyTorrent.Shared;
using Syno.TinyTorrent.Shared.Network;

namespace Syno.TinyTorrent.Subtitles;

// Which movies a job, a count, a choice or a reconciliation concerns.
internal sealed partial class Acquisition
{
    // The movies each scope would search, in SubtitleScope's order. Read current
    // membership from SQLite so Library selections and counts agree.
    internal async Task<int[]> Count(IReadOnlySet<long>? entries = null)
    {
        var scopes = Enum.GetValues<SubtitleScope>();
        if (_disposed)
        {
            return new int[scopes.Length];
        }
        try
        {
            var targets = await Primary(_lifetime.Token, entries).ConfigureAwait(false);
            return await Run(
                    connection =>
                    {
                        var history = History(connection);
                        return scopes
                            .Select(scope =>
                                Searchable(connection, history, targets, scope)
                                    .Select(target => target.Videos[0].EntryId)
                                    .Distinct()
                                    .Count()
                            )
                            .ToArray();
                    },
                    _lifetime.Token
                )
                .ConfigureAwait(false);
        }
        catch (SqliteException)
        {
            return new int[scopes.Length];
        }
        catch (OperationCanceledException)
        {
            System.Diagnostics.Debug.WriteLine("Subtitle candidate count cancelled.");
            return new int[scopes.Length];
        }
    }

    // Every torrent's movies, and the disk movies of subtitle work the person
    // started, with every subtitle a job or a created file can have. Disk movies
    // get no automatic work, so work over every target is not sized by every
    // movie on the PC. Reconciliation alone reads them all, because any of them
    // can have moved.
    private Task<Target[]> Targets(CancellationToken cancellation) =>
        Run(
            connection =>
            {
                var languages = new HashSet<string>(
                    EffectiveLanguages,
                    StringComparer.OrdinalIgnoreCase
                );
                // Explicit downloads can create more alternatives than the automatic limit.
                var ranks = 1 + MaximumExtras;
                using var command = connection.CreateCommand();
                // A found file is left out: the number after its language can
                // be a year or a date, as in Movie.en.2010.srt, and each rank
                // makes a target for every movie.
                command.CommandText =
                    "SELECT path,language FROM subtitle_outputs WHERE created=1 UNION SELECT path,language FROM subtitle_jobs;";
                using (var reader = command.ExecuteReader())
                    while (reader.Read())
                    {
                        languages.Add(reader.GetString(1));
                        ranks = Math.Max(
                            ranks,
                            SubtitleFile.Rank(reader.GetString(0), reader.GetString(1))
                        );
                    }
                return Grouped(Videos(connection), languages, ranks).ToArray();
            },
            cancellation
        );

    // The first subtitle of each movie that a search can serve: of the entries,
    // or of the whole collection. That is the torrents' movies: the person
    // expects the movies TinyTorrent downloaded, not a search for every movie on
    // the PC.
    private Task<Target[]> Primary(
        CancellationToken cancellation,
        IReadOnlySet<long>? entries = null
    ) =>
        Run(
            connection =>
            {
                var videos = entries is null
                    ? Videos(connection)
                    : Videos(connection, Neighbours(connection, Stems(connection, entries)), entries);
                return Grouped(videos, EffectiveLanguages, 1)
                    .Where(target =>
                        Eligible(target)
                        && (
                            entries is null
                                ? target.HasTorrent
                                : target.Videos.Any(video => entries.Contains(video.EntryId))
                        )
                    )
                    .ToArray();
            },
            cancellation
        );

    // The video's subtitle destination for the language. A video that left
    // the torrents, or shares its subtitle name with another video, has
    // Changed.
    private async Task<Target> Chosen(long entryId, string language, CancellationToken cancellation)
    {
        if (!Ready)
        {
            throw new SubtitleException(SubtitleFailure.Unconfigured);
        }
        var targets = await Primary(cancellation, new HashSet<long> { entryId })
            .ConfigureAwait(false);
        return targets.FirstOrDefault(target =>
                target.Language == language
                && target.Videos.Any(video => video.EntryId == entryId && video.Eligible)
            ) ?? throw new SubtitleException(SubtitleFailure.Changed);
    }

    // The movies the subtitle at the path belongs to, or null when no movie has
    // that destination. Only movies that share its folder and name can, so one
    // subtitle's work reads those and not the library.
    private static Target? TargetAt(SqliteConnection connection, string path, string language)
    {
        if (SubtitleFile.Stem(path, language) is not { } stem)
        {
            return null;
        }
        var videos = Videos(connection, Neighbours(connection, (string[])[stem]));
        return videos.Count == 0
            ? null
            : new Target(path, language, videos.ToArray())
            {
                Rank = SubtitleFile.Rank(path, language),
            };
    }

    private static IEnumerable<Target> Grouped(
        IEnumerable<Video> videos,
        IEnumerable<string> languages,
        int ranks
    )
    {
        var groups = videos
            .GroupBy(
                video => Path.ChangeExtension(video.FinalPath, null),
                StringComparer.OrdinalIgnoreCase
            )
            .Select(group => group.ToArray())
            .ToArray();
        foreach (var language in languages)
            for (var rank = 1; rank <= ranks; rank++)
                foreach (var group in groups)
                {
                    var path = SubtitleFile.Destination(group[0].FinalPath, language, rank);
                    yield return new Target(path, language, group) { Rank = rank };
                }
    }

    // The entries' paths without their extensions, which name their subtitles.
    private static IEnumerable<string> Stems(
        SqliteConnection connection,
        IEnumerable<long> entries
    )
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT path FROM locations WHERE entry_id=$entry;";
        var entry = command.Parameters.AddWithValue("$entry", 0L);
        var stems = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entryId in entries)
        {
            entry.Value = entryId;
            if (command.ExecuteScalar() is string path)
            {
                stems.Add(Path.ChangeExtension(path, null));
            }
        }
        return stems;
    }

    // Every entry whose path is one of the stems and an extension. Two movies
    // with one stem share their subtitles' names, so each is needed to see that
    // the other makes the name ambiguous. '/' follows '.', so the bounds hold
    // exactly the paths that go on with a dot, and the index of locations.path
    // serves them; LIKE would read the '%' or '_' of a folder name as a wildcard.
    private static HashSet<long> Neighbours(
        SqliteConnection connection,
        IEnumerable<string> stems
    )
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT entry_id,path FROM locations WHERE path>=$low AND path<$high;";
        var low = command.Parameters.AddWithValue("$low", string.Empty);
        var high = command.Parameters.AddWithValue("$high", string.Empty);
        var entries = new HashSet<long>();
        foreach (var stem in stems)
        {
            low.Value = stem + ".";
            high.Value = stem + "/";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                var found = Path.ChangeExtension(reader.GetString(1), null);
                if (StringComparer.OrdinalIgnoreCase.Equals(found, stem))
                {
                    entries.Add(reader.GetInt64(0));
                }
            }
        }
        return entries;
    }

    // Reads the torrents' movies, the disk movies of subtitle work the person
    // started and those of the chosen entries: at the listed entries, or
    // anywhere without a list.
    private static List<Video> Videos(
        SqliteConnection connection,
        IReadOnlySet<long>? listed = null,
        IReadOnlySet<long>? chosen = null
    )
    {
        using var command = connection.CreateCommand();
        command.Parameters.AddWithValue("$kind", (int)FileKind.Video);
        command.Parameters.AddWithValue(
            "$chosen",
            chosen is null ? DBNull.Value : JsonSerializer.Serialize(chosen)
        );
        IEnumerable<string> places = listed is null ? (string[])[string.Empty] : Lists(listed).Select(At);
        var videos = new List<Video>();
        foreach (var place in places)
        {
            command.CommandText = $"""
                SELECT {Video.Columns} FROM {Video.Tables}
                WHERE f.kind=$kind {place} AND (o.data_source='torrent'
                    OR f.entry_id IN (SELECT value FROM json_each($chosen))
                    OR (f.origin,f.file_index) IN (SELECT origin,file_index FROM subtitle_job_sources
                        UNION SELECT s.origin,s.file_index FROM subtitle_output_sources s
                        JOIN subtitle_outputs p USING(path,language) WHERE p.created=1));
                """;
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                videos.Add(Video.Read(reader));
            }
        }
        return videos;

        static string At(string entries) =>
            $"AND f.entry_id IN ({entries}) AND c.entry_id IN ({entries})";
    }

    // Entry IDs as lists of numbers for a statement on current_files: SQLite
    // finds a listed entry by its key, but for a parameter that holds the list
    // it reads every location. Several lists keep a statement below SQLite's
    // length limit.
    private static IEnumerable<string> Lists(IEnumerable<long> entries) =>
        entries.Chunk(1000).Select(part => string.Join(',', part));

    private bool Eligible(Target target) =>
        !target.IsAmbiguous
        && target.Videos.Any(video => video.Eligible)
        && EffectiveLanguages.Contains(target.Language, StringComparer.OrdinalIgnoreCase)
        && Supplier?.Supports(target.Language) == true;

    private static bool Current(
        SqliteConnection connection,
        IEnumerable<Video> videos,
        bool readable = false
    )
    {
        foreach (var video in videos)
        {
            using var command = connection.CreateCommand();
            command.CommandText = """
                SELECT 1 FROM collected_files f JOIN locations l USING(entry_id)
                WHERE f.origin=$origin AND f.file_index=$index AND l.path=$path COLLATE PATH
                    AND f.entry_id=$entry AND f.wanted=$wanted
                """;
            if (readable)
                command.CommandText += """
                     AND f.path=l.path COLLATE PATH AND f.size=$size AND f.complete=1
                        AND EXISTS(SELECT 1 FROM current_files c WHERE c.entry_id=f.entry_id AND c.readable=1)
                    """;
            command.Parameters.AddWithValue("$origin", video.Origin);
            command.Parameters.AddWithValue("$index", video.Index);
            command.Parameters.AddWithValue("$path", video.FinalPath);
            command.Parameters.AddWithValue("$entry", video.EntryId);
            command.Parameters.AddWithValue("$wanted", video.Wanted);
            command.Parameters.AddWithValue("$size", video.Size);
            if (command.ExecuteScalar() is not null)
                return true;
        }
        return false;
    }

    // The finished movies the scope searches, which Find accepts and Count
    // counts.
    private IEnumerable<Target> Searchable(
        SqliteConnection connection,
        IReadOnlyDictionary<string, SubtitleMatch> history,
        IEnumerable<Target> targets,
        SubtitleScope scope
    ) =>
        targets.Where(target =>
            target.Complete
            && Includes(history, target, scope)
            && (scope != SubtitleScope.New || CanLookup(connection, target))
        );

    private static bool Includes(
        IReadOnlyDictionary<string, SubtitleMatch> history,
        Target target,
        SubtitleScope scope
    ) =>
        scope == SubtitleScope.All
        || (
            history.TryGetValue(target.Path, out var outcome)
                ? outcome != SubtitleMatch.Exact
                : true
        );

    private bool CanLookup(SqliteConnection connection, Target target)
    {
        var lookup = LookupFor(target);
        var counter = SearchCount(lookup.FileName, lookup.Language);
        if (SearchProtection(connection, lookup) is null)
            return true;
        if (Supplier?.SupportsHash == true && lookup.Stage == SubtitleStage.Complete)
        {
            using var command = connection.CreateCommand();
            command.CommandText =
                "SELECT EXISTS(SELECT 1 FROM subtitle_jobs WHERE path=$path AND language=$language AND stage=$stage AND outcome IN ($nomatch,$complete));";
            command.Parameters.AddWithValue("$path", target.Path);
            command.Parameters.AddWithValue("$language", target.Language);
            command.Parameters.AddWithValue("$stage", (int)SubtitleStage.Complete);
            command.Parameters.AddWithValue("$nomatch", (int)SubtitleOutcome.NoMatch);
            command.Parameters.AddWithValue("$complete", (int)SubtitleOutcome.Complete);
            if (Convert.ToInt32(command.ExecuteScalar()) == 0)
                return policy.Read(connection, new LookupRequest(counter, counter))?.CanForce
                    != true;
        }
        return false;
    }

    // Search evidence follows the movie even when moving its saved subtitle failed.
    private static Dictionary<string, SubtitleMatch> History(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        // CROSS JOIN starts from the searched movies and finds the files of each
        // by their keys, instead of reading every file.
        command.CommandText = """
            SELECT j.path,j.language,j.match,l.path FROM subtitle_jobs j
            CROSS JOIN subtitle_job_sources s USING(path,language)
            CROSS JOIN source_files f USING(origin,file_index)
            CROSS JOIN locations l USING(entry_id)
            WHERE j.match IS NOT NULL AND EXISTS(SELECT 1 FROM collected_files c
                WHERE c.origin=f.origin AND c.file_index=f.file_index)
            ORDER BY j.path COLLATE PATH;
            """;
        using var reader = command.ExecuteReader();
        var history = new Dictionary<string, SubtitleMatch>(StringComparer.OrdinalIgnoreCase);
        while (reader.Read())
        {
            var path = reader.GetString(0);
            var language = reader.GetString(1);
            if (SubtitleFile.Rank(path, language) != 1)
                continue;
            var current = SubtitleFile.Destination(reader.GetString(3), language);
            if (
                !history.ContainsKey(current)
                || StringComparer.OrdinalIgnoreCase.Equals(path, current)
            )
                history[current] = (SubtitleMatch)reader.GetInt32(2);
        }
        return history;
    }

    private sealed class TargetIndex
    {
        private readonly Dictionary<
            (string Language, int Rank, string Origin, int Index),
            Target
        > _sources = [];
        private readonly Dictionary<(string Origin, int Index), Video> _videos = [];
        private readonly Dictionary<string, Dictionary<string, Target>> _languages = new(
            StringComparer.Ordinal
        );
        private readonly HashSet<string> _paths = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _kept = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<Target, int> _order = [];

        internal TargetIndex(Target[] targets)
        {
            foreach (var target in targets)
            {
                _order.Add(target, _order.Count);
                _paths.Add(target.Path);
                if (target.HasTorrent)
                    _kept.Add(target.Path);
                if (!_languages.TryGetValue(target.Language, out var paths))
                    _languages.Add(target.Language, paths = new(StringComparer.OrdinalIgnoreCase));
                paths.TryAdd(target.Path, target);
                foreach (var video in target.Videos)
                {
                    _videos.TryAdd((video.Origin, video.Index), video);
                    _sources.TryAdd(
                        (target.Language, target.Rank, video.Origin, video.Index),
                        target
                    );
                }
            }
        }

        internal Video? Find(string origin, int index) =>
            _videos.GetValueOrDefault((origin, index));

        internal Target? Find(string language, int rank, string origin, int index) =>
            _sources.GetValueOrDefault((language, rank, origin, index));

        internal Target? Find(string language, string path) =>
            _languages.TryGetValue(language, out var paths) ? paths.GetValueOrDefault(path) : null;

        internal bool Contains(string path) => _paths.Contains(path);

        // Whether a movie still keeps a created subtitle at the path in place,
        // in any language.
        internal bool Keeps(string path) => _kept.Contains(path);

        internal Target[] Order(IEnumerable<Target> targets) =>
            targets.Distinct().OrderBy(target => _order[target]).ToArray();
    }

    // The torrents whose completion search is not decided yet and whose files
    // are complete, at rest and read. CROSS JOIN starts from those few torrents,
    // so a job's read of its movie does not read every torrent.
    private const string Completed = """
        SELECT n.origin FROM new_origins n CROSS JOIN file_reads r USING(origin)
        WHERE r.complete=1 AND r.settled=1 AND r.collected=1
        """;

    // The completed torrents that the engine downloaded.
    private const string Finished = Completed + " AND r.downloaded=1";

    private sealed record Video(string Origin, int Index, string FinalPath)
    {
        // The columns Read takes, in its order, from Tables.
        internal const string Columns =
            $"f.origin,f.file_index,f.path,l.path,f.size,f.complete,c.readable,f.entry_id,f.wanted,f.origin IN ({Finished}),o.data_source='disk'";
        // o is the file's contribution. A location that a torrent lists
        // follows the torrent, as in current_files, so the disk file there is
        // no second movie.
        internal const string Tables = """
            collected_files f JOIN locations l USING(entry_id) JOIN current_files c USING(entry_id)
            JOIN contributions o ON o.origin=f.origin AND (o.data_source='torrent' OR NOT EXISTS(
                SELECT 1 FROM source_files t JOIN contributions u ON u.origin=t.origin
                WHERE t.entry_id=l.entry_id AND u.data_source='torrent'))
            """;

        internal static Video Read(SqliteDataReader reader) =>
            new(reader.GetString(0), reader.GetInt32(1), reader.GetString(3))
            {
                Path = reader.GetString(2),
                Size = reader.GetInt64(4),
                Complete = reader.GetBoolean(5),
                Readable = reader.GetBoolean(6),
                EntryId = reader.GetInt64(7),
                Wanted = reader.GetBoolean(8),
                JustFinished = reader.GetBoolean(9),
                Disk = reader.GetBoolean(10),
            };

        private bool IsExtra { get; } = FileName.Interpret(FinalPath).IsExtra;
        internal required string Path { get; init; }
        internal long EntryId { get; init; }
        internal long Size { get; init; }
        internal bool Complete { get; init; }
        internal bool Readable { get; init; }
        internal bool Wanted { get; init; }
        // Its torrent has finished, and its completion search is not decided yet.
        internal bool JustFinished { get; init; }
        // Disk discovery found it, at a location that no torrent lists.
        internal bool Disk { get; init; }
        internal bool Eligible => Wanted && !IsExtra;
        internal bool CanHash =>
            Eligible && Complete && Readable && Size >= SubtitleFile.HashMinimum;
    }

    // Rank 1 is the subtitle the person gets; higher ranks are the extra
    // guesses downloaded only when no subtitle matches the exact release.
    private sealed record Target(string Path, string Language, Video[] Videos)
    {
        internal SearchIntent? Fresh { get; init; }
        internal int Rank { get; init; } = 1;
        internal bool Manual { get; init; }
        internal int Guesses { get; init; } = 2;
        internal string? Reference { get; init; }
        internal SubtitleMatch? Match { get; init; }
        internal bool Complete => Videos.Any(video => video.Eligible && video.Complete);
        // Whether a torrent lists one of the movies, so a created subtitle here
        // stays in place. A disk movie keeps none: at the old location of a
        // torrent that moved or deleted its files, it is that torrent's file,
        // listed until the next refresh.
        internal bool HasTorrent => Videos.Any(video => !video.Disk);
        internal bool JustFinished =>
            Videos.Any(video => video.Eligible && video.JustFinished);
        internal bool IsAmbiguous { get; } =
            Videos
                .Select(video => video.FinalPath)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Skip(1)
                .Any();
    }
}
