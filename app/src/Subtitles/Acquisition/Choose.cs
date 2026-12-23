using Syno.TinyTorrent.Shared;
using Syno.TinyTorrent.Shared.Network;
using Syno.TinyTorrent.Shared.Storage;

namespace Syno.TinyTorrent.Subtitles;

internal sealed partial class Acquisition
{
    // Lists the supplier's subtitles for one video, so the person can choose
    // one when no release matches.
    internal Task<IReadOnlyList<SubtitleCandidate>> Candidates(
        long entryId,
        string language,
        CancellationToken cancellation,
        RetryCommand? command = null
    ) =>
        Ask(
            cancellation,
            async pending =>
            {
                var chosen = await Chosen(entryId, language, pending).ConfigureAwait(false);
                var target = chosen with { Manual = true };
                var lookup = LookupFor(target) with { Fresh = Fresh(target, command) };
                return await Lookup(lookup, pending, choices: true).ConfigureAwait(false);
            }
        );

    internal async Task<RequestBlock?> Protection(
        long entryId,
        string language,
        CancellationToken cancellation
    )
    {
        var lookup = LookupFor(await Chosen(entryId, language, cancellation).ConfigureAwait(false));
        return await Run(connection => Protection(connection, lookup), cancellation)
            .ConfigureAwait(false);
    }

    // Downloads the chosen subtitle beside the video, after any subtitles
    // already there, and records the movie as searched so the default Find
    // scope leaves it alone.
    internal Task Choose(
        long entryId,
        SubtitleCandidate candidate,
        CancellationToken cancellation,
        RetryCommand? command = null
    ) =>
        Ask(
            cancellation,
            async pending =>
            {
                var chosen = await Chosen(entryId, candidate.Language, pending)
                    .ConfigureAwait(false);
                var target = chosen with { Manual = true };
                var lookup = LookupFor(target) with { Fresh = Fresh(target, command) };
                if (
                    !await Download(Vacant(target), candidate, lookup, pending)
                        .ConfigureAwait(false)
                )
                    throw new SubtitleException(SubtitleFailure.Exists);
                await Run(
                        connection =>
                        {
                            CompleteChoice(connection, target);
                            Execute(connection, Database.Cleanup);
                            return true;
                        },
                        CancellationToken.None
                    )
                    .ConfigureAwait(false);
                await RefreshCounts().ConfigureAwait(false);
            }
        );
}
