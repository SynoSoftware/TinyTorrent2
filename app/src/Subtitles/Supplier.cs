using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Syno.TinyTorrent.Shared;
using Syno.TinyTorrent.Shared.Network;
using Syno.TinyTorrent.Subtitles.Suppliers;

namespace Syno.TinyTorrent.Subtitles;

/// <summary>
/// The host of one <see cref="ISupplier"/>. It sends the supplier's requests,
/// signs them, accounts for them in the request policy, follows their
/// redirects, asks for each page of a search, decodes subtitle files and
/// decides which subtitles fit a file.
/// </summary>
internal sealed class Supplier(ISupplier supplier, RequestPolicy policy)
{
    internal static IReadOnlyList<Supplier> CreateAll(RequestPolicy policy) =>
        (Supplier[])[new(new OpenSubtitles(), policy), new(new SubDL(), policy), new(new SubSource(), policy)];

    internal static IEnumerable<string> AllLanguages =>
        OpenSubtitles
            .LanguageCodes.Keys.Concat(SubDL.LanguageCodes.Keys)
            .Concat(SubSource.LanguageCodes.Keys);

    internal SubtitleSupplier SupplierId => supplier.SupplierId;

    // A password supplier sends the built-in key with every request, so it
    // works only in a release that has one.
    internal bool Available => Access != Access.Password || HasBuiltInKey;
    internal Access Access => supplier.Access;
    internal bool HasBuiltInKey => supplier.BuiltInKey is not null;
    internal bool SupportsHash => supplier.SupportsHash;
    internal Uri Privacy => supplier.Privacy;
    internal Uri Terms => supplier.Terms;
    internal IReadOnlyList<string> Languages => supplier.Codes.Keys.ToArray();

    internal bool Supports(string language) => supplier.Codes.ContainsKey(language);

    internal string Question(SubtitleLookup lookup) => supplier.Question(lookup);

    internal bool Configured(Account account) => Available && Accepts(account);

    // Whether the supplier can serve this kind of account: a password
    // supplier signs in or not at all, and a key supplier takes the person's
    // own key, or the built-in key when the release has one.
    internal bool Accepts(Account account) =>
        account switch
        {
            Account.BuiltIn => Access == Access.Password || HasBuiltInKey,
            Account.OwnKey => Access != Access.Password,
            Account.SignedIn => Access == Access.Password,
            Account.PasswordNeeded => false,
            _ => throw new ArgumentOutOfRangeException(nameof(account)),
        };

    internal async Task<Allowance> Allowance(Account account)
    {
        var search = await policy
            .Read(Request(account, "search"), CancellationToken.None)
            .ConfigureAwait(false);
        var download = await policy
            .Read(Scope(account, "download"), CancellationToken.None)
            .ConfigureAwait(false);
        return new(Reset(search), Reset(download));

        static DateTimeOffset? Reset(RequestBlock? block) =>
            block is { Kind: RequestBlockKind.RemoteWait or RequestBlockKind.Allowance }
                ? block.RetryAt
                : null;
    }

    /// <summary>The supplier's identity in the shared request policy.</summary>
    internal string ProviderId => SupplierId.ToString().ToLowerInvariant();

    // A password supplier's requests belong to the user, and all requests
    // without sign-in to one shared identity; a key supplier's requests
    // belong to their key.
    internal ProviderAccess Scope(Account account, string operation) =>
        new(
            ProviderId,
            RequestKey.Digest(
                account switch
                {
                    Account.SignedIn signedIn => signedIn.Username,
                    Account.PasswordNeeded needed => needed.Username,
                    _ when Access == Access.Password => string.Empty,
                    _ => ApiKey(account),
                }
            ),
            operation
        );

    /// <summary>The allowance every API request spends: the API key's.</summary>
    internal ProviderAccess QuotaScope(Account account) =>
        new(ProviderId, RequestKey.Digest(ApiKey(account)), string.Empty);

    internal ProviderAccess Authentication(Account account) => Scope(account, string.Empty);

    /// <summary>
    /// A request of the operation to the supplier's API, as the request policy
    /// judges it.
    /// </summary>
    internal OutboundRequest Request(Account account, string operation) =>
        new(Scope(account, operation))
        {
            Windows = supplier.RateWindows,
            Authentication = Authentication(account),
            Allowance = QuotaScope(account),
        };

    // The key a request sends: the person's own, or else the one built into
    // the release, which a password supplier always sends.
    private string ApiKey(Account account) =>
        account is Account.OwnKey own ? own.Key : supplier.BuiltInKey ?? string.Empty;

    internal async Task Check(ProviderHttp http, Account account, CancellationToken cancellation)
    {
        var command = new RetryCommand(DateTimeOffset.UtcNow.UtcTicks) { Recheck = true };
        var operation = new Operation(http, account, _ => Task.CompletedTask)
        {
            Purpose = "check",
            Fresh = new(command, RequestKey.Create(Scope(account, "check").ProviderId, "check", [])),
        };
        await Answer(async () =>
            {
                await supplier.Check(Client(operation), cancellation).ConfigureAwait(false);
                return true;
            })
            .ConfigureAwait(false);
        await policy.Succeed(Scope(account, "check")).ConfigureAwait(false);
        await policy.Succeed(Authentication(account)).ConfigureAwait(false);
    }

    internal async Task<byte[]> Download(
        ProviderHttp http,
        Account account,
        SubtitleLookup lookup,
        SubtitleCandidate candidate,
        CancellationToken cancellation
    )
    {
        var operation = new Operation(http, account, lookup.Validate)
        {
            Purpose = "download",
            Fresh = lookup.Fresh,
        };
        ProviderReply reply;
        try
        {
            reply = await Answer(() => supplier.Download(candidate, Client(operation), cancellation))
                .ConfigureAwait(false);
        }
        catch (SubtitleException error)
            when (error.Reason == SubtitleFailure.Format && operation.ApiReply is { } access)
        {
            throw await Backoff(access).ConfigureAwait(false);
        }
        var bytes = await Answer(() => Decode(reply, cancellation)).ConfigureAwait(false);
        await policy.Succeed(Scope(account, "download")).ConfigureAwait(false);
        return bytes;
    }

    /// <summary>
    /// Lists the subtitles that fit the file, and records the search's outcome
    /// in the request policy.
    /// </summary>
    /// <exception cref="SubtitleException">
    /// The search failed; its retry time is the hold's. An answer the supplier
    /// cannot read, or a search that runs out of time, backs off searches as
    /// <see cref="SubtitleFailure.Network"/>.
    /// </exception>
    internal async Task<SubtitleSearch> Candidates(
        ProviderHttp http,
        Account account,
        SubtitleLookup lookup,
        CancellationToken cancellation
    )
    {
        if (!Available)
            throw new SubtitleException(SubtitleFailure.Unavailable);
        if (!supplier.Codes.TryGetValue(lookup.Language, out var code))
            throw new SubtitleException(SubtitleFailure.Unavailable);
        var operation = new Operation(http, account, lookup.Validate)
        {
            Fresh = lookup.Fresh,
            GivesWay = lookup.GivesWay,
        };
        var query = new SubtitleQuery(
            FileName.Interpret(lookup.FileName),
            lookup.FileName,
            lookup.Language,
            code
        )
        {
            Hash = SupportsHash ? lookup.Hash : null,
            Size = lookup.Size,
        };
        // ProviderHttp bounds each request and holds one that times out. The
        // deadline bounds the whole search, whose pages can each arrive in time.
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        deadline.CancelAfter(TimeSpan.FromSeconds(60));
        SubtitleSearch found;
        try
        {
            found = await Search(query, Client(operation), deadline.Token).ConfigureAwait(false);
        }
        catch (Exception error)
            when (error is SubtitleException { Reason: SubtitleFailure.Format }
                || error is OperationCanceledException
                    && deadline.IsCancellationRequested
                    && !cancellation.IsCancellationRequested
            )
        {
            throw await Backoff(Scope(account, "search")).ConfigureAwait(false);
        }
        await policy.Succeed(Scope(account, "search")).ConfigureAwait(false);
        return found;
    }

    // A supplier that lists subtitles by title lists those of the one title
    // the file names. A catalogue that lists no title at all is an empty
    // answer, and so is a search whose every page lists no subtitle.
    private async Task<SubtitleSearch> Search(
        SubtitleQuery query,
        SupplierClient client,
        CancellationToken cancellation
    )
    {
        var catalogue = await Answer(() => supplier.Titles(query, client, cancellation))
            .ConfigureAwait(false);
        if (catalogue is { } titles)
        {
            if (Choose(query.Release, titles) is not { } titleId)
                return new([], titles.Count == 0);
            query = query with { Title = new(titleId, titles[titleId]) };
        }
        var candidates = new List<SubtitleCandidate>();
        var empty = true;
        Listing? title = null;
        for (var page = 1; ; page++)
        {
            var reply = await Answer(() => supplier.Search(query, page, client, cancellation))
                .ConfigureAwait(false);
            // A supplier that matches the file to a title answers every page for
            // that title, so a page under another title contradicts the first.
            if (reply.Pages < 0 || (page > 1 && !Same(title, reply.Title)))
            {
                throw new SubtitleException(SubtitleFailure.Format);
            }
            title = reply.Title;
            empty &= reply.Empty;
            var named = Named(query, reply.Title);
            if (named)
            {
                candidates.AddRange(reply.Candidates.Where(candidate => Fits(query, candidate)));
            }
            // A title that is not the file's costs no further page.
            if ((reply.Candidates.Count > 0 && !named) || page >= reply.Pages)
            {
                break;
            }
        }
        return new(candidates, empty);
    }

    private async Task<SubtitleException> Backoff(ProviderAccess access)
    {
        var hold = await policy.Fail(access, new(RequestBlockKind.Backoff)).ConfigureAwait(false);
        return new SubtitleException(SubtitleFailure.Network, hold.RetryAt);
    }

    // Runs one of the supplier's operations. An answer with a shape its reader
    // did not expect can throw anything, so it is an answer the supplier cannot
    // read, which fails this operation alone. The host's own failures pass the
    // supplier on their way out of Send, so they keep their meaning.
    private static async Task<T> Answer<T>(Func<Task<T>> operation)
    {
        try
        {
            return await operation().ConfigureAwait(false);
        }
        catch (Exception error)
            when (error
                    is not (
                        SubtitleException
                        or OperationCanceledException
                        or RequestBlockedException
                        or StepYieldedException
                        or SqliteException
                    )
            )
        {
            System.Diagnostics.Debug.WriteLine($"Unreadable supplier answer: {error}");
            throw new SubtitleException(SubtitleFailure.Format);
        }
    }

    private static Task<byte[]> Decode(ProviderReply reply, CancellationToken cancellation)
    {
        var content = reply.Header("Content-Type");
        var charset =
            content is not null && MediaTypeHeaderValue.TryParse(content, out var media)
                ? media.CharSet?.Trim('"')
                : null;
        return SubtitleFile.Decode(reply.Bytes, charset, cancellation);
    }

    private SupplierClient Client(Operation operation) =>
        new(operation.Account, (request, kind, token) => Send(operation, request, kind, token));

    // Sends one of the supplier's requests, and each redirect of it that the
    // supplier allows, after checking that the work is still wanted.
    private async Task<ProviderReply> Send(
        Operation operation,
        HttpRequestMessage request,
        SupplierRequest kind,
        CancellationToken cancellation
    )
    {
        operation.ApiReply = null;
        if (kind != SupplierRequest.Link)
        {
            if (!Configured(operation.Account))
                throw new SubtitleException(SubtitleFailure.Unconfigured);
            supplier.Authenticate(request, ApiKey(operation.Account));
        }
        var message = request;
        try
        {
            for (var redirect = 0; ; redirect++)
            {
                cancellation.ThrowIfCancellationRequested();
                // A redirect belongs to a request already sent, so only the
                // first request gives way.
                if (redirect == 0 && operation.GivesWay?.Invoke() == true)
                    throw new StepYieldedException();
                await operation.Validate(cancellation).ConfigureAwait(false);
                cancellation.ThrowIfCancellationRequested();
                var call = Call(operation, message, kind);
                ProviderReply reply;
                try
                {
                    reply = await operation
                        .Http.Send(
                            call,
                            kind is SupplierRequest.File or SupplierRequest.Link
                                ? ProviderHttp.FileLimit
                                : ProviderHttp.JsonLimit,
                            cancellation
                        )
                        .ConfigureAwait(false);
                    if ((int)reply.Status is < 300 or >= 400)
                    {
                        // An API request's success counts when its operation
                        // completes, because a reply it cannot read fails it.
                        if (kind is SupplierRequest.SignIn or SupplierRequest.Link)
                            await policy.Succeed(call.Request.Access).ConfigureAwait(false);
                        if (kind is not (SupplierRequest.File or SupplierRequest.Link))
                            operation.ApiReply = call.Request.Access;
                        return reply;
                    }
                    // A redirect the supplier does not allow fails like any
                    // other reply that is not a success.
                    if (
                        redirect == 3
                        || !Uri.TryCreate(message.RequestUri, reply.Header("Location"), out var target)
                        || !ProviderHttp.CanFollow(target)
                        || !supplier.CanRedirect(message.RequestUri!, target)
                    )
                        throw await ProviderHttp
                            .Fail(call, ReplyFailure.Unavailable, reply.RetryAt)
                            .ConfigureAwait(false);
                    // The redirect carries the request's headers, which hold
                    // the key and the session.
                    var next = new HttpRequestMessage(HttpMethod.Get, target);
                    foreach (var header in message.Headers)
                        next.Headers.TryAddWithoutValidation(header.Key, header.Value);
                    if (message != request)
                        message.Dispose();
                    message = next;
                }
                catch (ReplyException error)
                {
                    throw Failure(error);
                }
            }
        }
        finally
        {
            if (message != request)
                message.Dispose();
        }
    }

    private ProviderCall Call(Operation operation, HttpRequestMessage message, SupplierRequest kind)
    {
        var account = operation.Account;
        var link = kind == SupplierRequest.Link;
        var download = operation.Purpose == "download";
        // A file link belongs to its host, not to the account and its limits.
        var outbound = link
            ? new OutboundRequest(
                new(ProviderId, RequestKey.Digest(message.RequestUri!.Host), "file")
            )
            : Request(
                account,
                kind == SupplierRequest.SignIn ? "authentication" : operation.Purpose
            );
        return new ProviderCall(message, policy, outbound)
        {
            Fresh = operation.Fresh,
            CanRedirect = message.Method == HttpMethod.Get,
            Renewable = kind == SupplierRequest.Session,
            // A download's requests name its subtitle, except the sign-in
            // that serves it.
            NamesResource = download && kind != SupplierRequest.SignIn,
            // A 402 says that an allowance is used up, as a supplier's own
            // report of used-up downloads does.
            Quota = reply =>
            {
                var exhausted = link ? null : supplier.UsedUp(message, reply);
                return exhausted is null && reply.Status != HttpStatusCode.PaymentRequired
                    ? null
                    : new Quota(
                        download ? Scope(account, "download") : outbound.Access,
                        exhausted?.Until ?? reply.RetryAt
                    );
            },
        };
    }

    // The failure's retry time is the hold's. A missing download reference is
    // Format, which Acquisition holds for that reference alone.
    private static SubtitleException Failure(ReplyException error) =>
        error switch
        {
            ReplyException.Held held => new(
                held.Failure switch
                {
                    ReplyFailure.Refused => SubtitleFailure.Authentication,
                    ReplyFailure.Wait => SubtitleFailure.Quota,
                    ReplyFailure.Unavailable or ReplyFailure.Invalid => SubtitleFailure.Network,
                    _ => throw new ArgumentOutOfRangeException(nameof(error)),
                },
                held.Hold.RetryAt
            ),
            ReplyException.Expired => new(SubtitleFailure.Authentication),
            ReplyException.Missing => new(SubtitleFailure.Format),
            ReplyException.Route => new(SubtitleFailure.Route),
            _ => throw new ArgumentOutOfRangeException(nameof(error)),
        };

    private sealed record Operation(
        ProviderHttp Http,
        Account Account,
        Func<CancellationToken, Task> Validate
    )
    {
        internal string Purpose { get; init; } = "search";
        // Only while the supplier reads an API answer. A missing request or
        // a broken file affects just the subtitle it names.
        internal ProviderAccess? ApiReply { get; set; }
        internal FreshRequest? Fresh { get; init; }
        internal Func<bool>? GivesWay { get; init; }
    }

    // Whether a subtitle can serve the file. A supplier reports a season
    // exactly for an episode's subtitle, so the season also tells an
    // episode's subtitle from a movie's. An unreported episode does not count
    // against the subtitle.
    private static bool Fits(SubtitleQuery query, SubtitleCandidate candidate)
    {
        var release = query.Release;
        return !candidate.Forced
            && candidate.Season == release.Season
            && SameYear(release, candidate.Year)
            && (candidate.Episode is not { } episode || release.Episodes.Contains(episode));
    }

    // Whether a page's subtitles are listed under the file's title. They need
    // no title of their own when the query named the file's title or hash.
    private static bool Named(SubtitleQuery query, Listing? title) =>
        query.Title is not null
        || query.Hash is not null
        || title is { } listing && Matches(query.Release, listing);

    // Whether two pages of one answer are listed under the same title. A
    // record compares its list of titles by reference, so its own equality
    // does not serve.
    private static bool Same(Listing? first, Listing? second) =>
        first is null
            ? second is null
            : second is not null
                && first.Kind == second.Kind
                && first.Year == second.Year
                && first.Season == second.Season
                && first.Episode == second.Episode
                && first.Titles.SequenceEqual(second.Titles);

    // Chooses, by the supplier's own key, the listing that names the file:
    // the one listing that matches it, or else the one whose title holds the
    // file's title words, as "Death on the Brandywine" holds a file's
    // "Brandywine". Null when none qualifies or several do.
    private static long? Choose(Release release, IReadOnlyDictionary<long, Listing> listings)
    {
        var exact = listings.Where(pair => Matches(release, pair.Value)).ToArray();
        if (exact.Length > 0)
            return exact.Length == 1 ? exact[0].Key : null;
        var near = listings
            .Where(pair =>
                Agrees(release, pair.Value)
                && pair.Value.Titles.Any(title => Within(release, title))
            )
            .ToArray();
        return near.Length == 1 ? near[0].Key : null;
    }

    // Whether the listing is the file's title, by its kind, season, year and
    // title words. A file name spells "U.N.C.L.E." as "U N C L E", so titles
    // compare by their words alone, in either form.
    private static bool Matches(Release release, Listing listing)
    {
        if (!Agrees(release, listing))
        {
            return false;
        }
        var keys = FileName.TitleKeys(release.Title);
        return listing.Titles.Any(title => FileName.TitleAgrees(title, keys));
    }

    private static bool Agrees(Release release, Listing listing) =>
        listing.Kind == release.Kind
        && (listing.Season is null || listing.Season == release.Season)
        && (listing.Episode is not { } episode || release.Episodes.Contains(episode))
        && SameYear(release, listing.Year);

    // A file name carries a year to tell same-named titles apart, such as the
    // two Doctor Who shows, so a reported year must be the file's. An
    // unreported year does not count against the match.
    private static bool SameYear(Release release, int? year) =>
        release.Year is null || year is null || year == release.Year;

    private static bool Within(Release release, string title) =>
        FileName
            .TitleKeys(title)
            .Zip(FileName.TitleKeys(release.Title))
            .Any(pair =>
                (" " + pair.First + " ").Contains(
                    " " + pair.Second + " ",
                    StringComparison.Ordinal
                )
            );

    private static readonly string[] Editions =
    [
        "extended",
        "director",
        "directors",
        "unrated",
        "uncut",
        "imax",
        "theatrical",
        "remastered",
    ];
    internal static readonly string[] HearingImpaired = ["sdh", "hi"];

    // A subtitle made for another release of the title fits best when it
    // shares the edition, which decides the cut, then the source and release
    // tags, which decide the timing.
    internal static int Likeness(Release release, string name)
    {
        var file = FileName.Words(FileName.Normalize(release.Name)).ToHashSet();
        var other = FileName.Words(FileName.Normalize(name)).ToHashSet();
        var score = file.Count(other.Contains);
        if (Source(file) is { } source && Source(other) is { } candidate)
            score += source == candidate ? 4 : -4;
        if (!file.Where(Editions.Contains).ToHashSet().SetEquals(other.Where(Editions.Contains)))
            score -= 8;
        // Hearing-impaired subtitles add sound descriptions most people
        // don't want, so they lose ties.
        if (other.Overlaps(HearingImpaired) && !file.Overlaps(HearingImpaired))
            score -= 1;
        return score;
    }

    private static string? Source(HashSet<string> words) =>
        words.Overlaps((string[])["bluray", "blu", "bdrip", "brrip", "bdremux", "remux"]) ? "bluray"
        : words.Overlaps((string[])["web", "webdl", "webrip"]) ? "web"
        : words.Contains("hdtv") ? "hdtv"
        : words.Overlaps((string[])["dvd", "dvdrip"]) ? "dvd"
        : null;

    internal static bool SameRelease(Release release, string name)
    {
        var candidate = FileName.Interpret(
            FileName.Kind(name) == FileKind.Video ? name : name + ".mkv"
        );
        return release.Season == candidate.Season
            && release.Episodes.SequenceEqual(candidate.Episodes)
            && release.Year == candidate.Year
            && string.Equals(
                FileName.Normalize(release.Name),
                FileName.Normalize(candidate.Name),
                StringComparison.Ordinal
            );
    }

    internal static JsonDocument Parse(byte[] bytes)
    {
        try
        {
            var document = JsonDocument.Parse(bytes);
            if (document.RootElement.ValueKind == JsonValueKind.Object)
                return document;
            document.Dispose();
            throw new SubtitleException(SubtitleFailure.Format);
        }
        catch (JsonException)
        {
            throw new SubtitleException(SubtitleFailure.Format);
        }
    }
}

internal sealed record SubtitleLookup(
    string FileName,
    string Language,
    Func<CancellationToken, Task> Validate
)
{
    internal FreshRequest? Fresh { get; init; }
    // Whether the search should stop before its next request, which then
    // throws StepYieldedException. Only the worker's searches give way.
    internal Func<bool>? GivesWay { get; init; }
    internal SubtitleStage Stage { get; init; }
    internal string? Hash { get; init; }
    internal long Size { get; init; }
    internal int Guesses { get; init; } = 2;
}

// One subtitle a supplier offers. Reference is the supplier's own handle for
// downloading it; Label is what the person sees when choosing.
internal sealed record SubtitleCandidate(
    string Language,
    string Release,
    string Label,
    string Reference
)
{
    public bool HashMatch { get; init; }
    public bool Exact { get; init; }

    // What the supplier reports about the subtitle. The host matches these
    // before an answer is saved, so they are not public and a saved answer
    // keeps none of them.

    /// <summary>
    /// The year of the subtitle's title: the movie's, or the show's first. A
    /// supplier whose year means something else for a show reports none.
    /// </summary>
    internal int? Year { get; init; }
    internal int? Season { get; init; }
    internal int? Episode { get; init; }
    internal bool Forced { get; init; }
}

/// <summary>
/// A supplier's answer: its subtitles, and whether it lists no subtitle at
/// all.
/// </summary>
internal sealed record SubtitleSearch(
    IReadOnlyList<SubtitleCandidate> Candidates,
    bool Empty = false
)
{
    /// <summary>
    /// One reply of a supplier's search: a page of its answer, and how many
    /// pages the answer has.
    /// </summary>
    internal sealed record Reply(IReadOnlyList<SubtitleCandidate> Candidates, long Pages)
    {
        /// <summary>Whether the page lists no subtitle at all.</summary>
        internal bool Empty { get; init; }

        /// <summary>
        /// The title the supplier lists the page's subtitles under, when it
        /// matched the file itself to a title. The host checks that it is the
        /// file's, and that every page reports the same one.
        /// </summary>
        internal Listing? Title { get; init; }
    }
}

internal sealed record Allowance(
    DateTimeOffset? RequestReset = null,
    DateTimeOffset? DownloadReset = null
)
{
    internal DateTimeOffset? RetryAt =>
        RequestReset is { } request && (DownloadReset is null || request > DownloadReset)
            ? request
            : DownloadReset;
}
