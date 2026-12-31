using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Syno.TinyTorrent.Shared;
using Syno.TinyTorrent.Shared.Network;
using SupplierType = Syno.TinyTorrent.Subtitles.Supplier;

namespace Syno.TinyTorrent.Subtitles;

// Searches the supplier for a movie's subtitles, or reads a saved answer, and
// judges which of them match.
internal sealed partial class Acquisition
{
    private readonly Dictionary<long, RetryCommand> _retryCommands = [];

    // What the supplier is asked for a target: its file's name and language at
    // its stage. The lookup is valid while the target's videos are current.
    private SubtitleLookup LookupFor(Target target) =>
        new SubtitleLookup(
            Path.GetFileName(target.Videos[0].FinalPath),
            target.Language,
            token => Validate(target, token)
        )
        {
            Stage = Stage(target),
            Guesses = target.Guesses,
        };

    private SubtitleStage Stage(Target target)
    {
        var complete =
            Supplier?.SupportsHash == true
                ? target.Videos.Any(video => video.CanHash)
                : target.Complete;
        return complete ? SubtitleStage.Complete : SubtitleStage.Release;
    }

    private async Task<IReadOnlyList<SubtitleCandidate>> Lookup(
        SubtitleLookup lookup,
        CancellationToken cancellation,
        bool choices = false
    )
    {
        await lookup.Validate(cancellation).ConfigureAwait(false);
        var supplier = RequireSupplier(SupplierId);
        var counter = SearchCount(lookup.FileName, lookup.Language);
        var downloaded = false;
        var questions = new List<RequestKey>();
        async Task<IReadOnlyList<SubtitleCandidate>> Read(SubtitleLookup question)
        {
            var key = SearchKey(question);
            questions.Add(key);
            var saved = await Run(
                    connection =>
                        SavedSearch(connection, key, question.Fresh?.Command.Accepted ?? 0),
                    cancellation
                )
                .ConfigureAwait(false);
            if (saved is not null)
                return saved.Candidates;
            if (question.Fresh is null)
            {
                if (
                    await policy
                        .Read(new LookupRequest(key, counter), cancellation)
                        .ConfigureAwait(false) is
                    { } block
                )
                    throw new RequestBlockedException(block);
            }
            var answer = await RecordFailure(
                    () => supplier.Candidates(http, _account, question, cancellation)
                )
                .ConfigureAwait(false);
            await Run(
                    connection =>
                    {
                        Execute(
                            connection,
                            """
                            INSERT INTO subtitle_searches(provider_id,question_id,answer,checked) VALUES($provider,$question,$answer,$checked)
                            ON CONFLICT(provider_id,question_id) DO UPDATE SET answer=excluded.answer,reusable=1,rejected=0,checked=excluded.checked;
                            """,
                            ("$provider", key.ProviderId),
                            ("$question", key.QuestionId),
                            ("$checked", DateTimeOffset.UtcNow.UtcTicks),
                            ("$answer", JsonSerializer.Serialize(answer))
                        );
                        RequestPolicy.Record(
                            connection,
                            new(key),
                            answer.Empty ? RequestOutcome.Missing
                                : answer.Candidates.Count == 0 ? RequestOutcome.NoMatch
                                : RequestOutcome.Answered
                        );
                        return true;
                    },
                    CancellationToken.None
                )
                .ConfigureAwait(false);
            downloaded = true;
            return answer.Candidates;
        }
        var release = FileName.Interpret(lookup.FileName);
        if (!release.IsSearchable)
            return [];
        var candidates = await Read(lookup).ConfigureAwait(false);
        var exact = Exact(release, candidates);
        if (!choices && exact is null && lookup.Hash is not null)
        {
            candidates = await Read(lookup with { Hash = null }).ConfigureAwait(false);
            exact = Exact(release, candidates);
        }
        // A saved answer says nothing about access or reach, so only a new one
        // ends a refusal or a network failure.
        if (downloaded)
        {
            Answered(SubtitleFailure.None);
            await policy
                .Record(new(counter, counter), RequestOutcome.Answered)
                .ConfigureAwait(false);
        }
        if (exact is null)
            await Run(
                    connection =>
                    {
                        foreach (var key in questions)
                            Execute(
                                connection,
                                "UPDATE subtitle_searches SET rejected=1 WHERE provider_id=$provider AND question_id=$question;",
                                ("$provider", key.ProviderId),
                                ("$question", key.QuestionId)
                            );
                        return true;
                    },
                    CancellationToken.None
                )
                .ConfigureAwait(false);
        if (choices)
            return candidates;
        if (exact is not null)
            return (SubtitleCandidate[])[exact with { Exact = true }];
        if (supplier.SupportsHash && lookup.Stage == SubtitleStage.Release)
            return [];
        return candidates
            .OrderByDescending(candidate => SupplierType.Likeness(release, candidate.Release))
            .DistinctBy(candidate => candidate.Reference)
            .DistinctBy(candidate => FileName.Normalize(candidate.Release))
            .Take(lookup.Guesses)
            .ToArray();
    }

    private static SubtitleCandidate? Exact(
        Release release,
        IEnumerable<SubtitleCandidate> candidates
    ) =>
        candidates.FirstOrDefault(candidate =>
            candidate.HashMatch || SupplierType.SameRelease(release, candidate.Release)
        );

    private RequestKey SearchCount(string fileName, string language) =>
        RequestKey.Create(
            RequireSupplier(SupplierId).ProviderId,
            "search-count",
            (string[])[Query(fileName), language]
        );

    // What the search limit counts for a video: its title and year, with the
    // season and episodes, so another copy or release of the same movie
    // shares the count.
    private static string Query(string path)
    {
        var release = FileName.Interpret(path);
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{FileName.TitleKey(release.Title)} {release.Year} {release.Season} {string.Join(' ', release.Episodes)}"
        );
    }

    private RequestKey SearchKey(SubtitleLookup lookup) =>
        RequestKey.Create(
            RequireSupplier(SupplierId).ProviderId,
            "search",
            (string[])[
                RequireSupplier(SupplierId).Question(lookup),
                lookup.Language,
                lookup.Hash ?? string.Empty,
                lookup.Hash is null
                    ? string.Empty
                    : lookup.Size.ToString(CultureInfo.InvariantCulture),
                RequireSupplier(SupplierId).Scope(_account, "search").Identity,
                lookup.Stage.ToString(),
            ]
        );

    private static SubtitleSearch? SavedSearch(
        SqliteConnection connection,
        RequestKey key,
        long since = 0
    )
    {
        using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT answer FROM subtitle_searches WHERE provider_id=$provider AND question_id=$question AND reusable=1 AND checked>=$since;";
        command.Parameters.AddWithValue("$since", since);
        command.Parameters.AddWithValue("$provider", key.ProviderId);
        command.Parameters.AddWithValue("$question", key.QuestionId);
        return command.ExecuteScalar() is string json
            ? JsonSerializer.Deserialize<SubtitleSearch>(json)
            : null;
    }

    private RequestBlock? SearchProtection(SqliteConnection connection, SubtitleLookup lookup)
    {
        var key = SearchKey(lookup);
        var saved = SavedSearch(connection, key);
        if (saved is null || saved.Candidates.Count == 0)
            return policy.Read(
                connection,
                new LookupRequest(key, SearchCount(lookup.FileName, lookup.Language))
            );
        return Exact(FileName.Interpret(lookup.FileName), saved.Candidates) is null
            ? new(RequestBlockKind.NoMatch)
            : null;
    }

    private RequestBlock? Protection(SqliteConnection connection, SubtitleLookup lookup)
    {
        var request = RequireSupplier(SupplierId).Request(_account, "search");
        return policy.Read(connection, request) ?? SearchProtection(connection, lookup);
    }

    // The fresh answer the person's command asks for; none without a command.
    private FreshRequest? Fresh(Target target, RetryCommand? command) =>
        command is null
            ? null
            : new(command, SearchCount(target.Videos[0].FinalPath, target.Language));

    private FreshRequest? Fresh(Target target)
    {
        if (
            target.Fresh is not { } intent
            || intent.Key != SearchCount(target.Videos[0].FinalPath, target.Language)
        )
            return null;
        if (!_retryCommands.TryGetValue(intent.Accepted, out var command))
            _retryCommands.Add(intent.Accepted, command = new(intent.Accepted));
        return new(command, intent.Key);
    }

    private sealed record SearchIntent(RequestKey Key, long Accepted);
}
