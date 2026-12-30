using System.Reflection;
using System.Text.Json;
using Microsoft.UI.Xaml.Controls;
using Syno.TinyTorrent.Library;
using Syno.TinyTorrent.Shared;
using Syno.TinyTorrent.Shared.Engine;
using Syno.TinyTorrent.Shared.Network;
using Syno.TinyTorrent.Subtitles;
using Syno.TinyTorrent.Torrents;
using Windows.Graphics;

namespace Syno.TinyTorrent.Shell;

public sealed partial class MainWindow
{
    // Shows every dialog but Add in the states that change its layout. The
    // engine answers for real torrents; the sizes, the search results and the
    // failures are set here, because the fixture's files are tiny and the
    // review reaches no website.
    private async Task CaptureDialogLayout(List<object> outcomes, List<string> completed)
    {
        Model.Features.CanStart = true;
        Model.RequestSnapshot();
        await Model.Navigation.Navigate(WindowPage.Library);
        await CaptureReady(Model.Library, () => Model.Library.IsAvailable);
        var subtitles =
            Model.Subtitles
            ?? throw new InvalidOperationException("Library has no subtitle acquisition.");
        await subtitles.SetEnabled(false);
        await subtitles.SelectSupplier(SubtitleSupplier.SubDL);
        await subtitles.Save(
            subtitles.Edit(SubtitleSupplier.SubDL) with
            {
                Input = new AccountInput.OwnKey(new Secret.Typed("offline-capture")),
            }
        );
        await subtitles.SetLanguages((string[])["en", "es"]);
        await ShowTorrents();
        foreach (
            var (language, theme, width, height) in new[]
            {
                ("en", "light", 1040, 680),
                ("es", "dark", 720, 560),
            }
        )
        {
            Model.SelectLanguage(language);
            await CaptureReady(Model, () => Model.CanClose && Model.Text.Language == language);
            await Model.Settings.Theme.Select(theme);
            await CaptureReady(Model, () => Model.CanClose && Model.Theme == theme);
            var scale = Root.XamlRoot.RasterizationScale;
            AppWindow.ResizeClient(new SizeInt32((int)(width * scale), (int)(height * scale)));
            await CaptureLayout();
            var prefix = $"{language}-{width}x{height}-";
            // A snapshot would put the fixture's own sizes and questions back.
            Model.PauseCaptureSnapshots(true);
            await CaptureFileLayouts(prefix);
            Model.PauseCaptureSnapshots(false);
            await CaptureEditorLayouts(prefix);
            await CaptureSearchLayouts(prefix, subtitles);
            await CaptureNotifications(prefix, Model.Torrents[0]);
            await CaptureTips(prefix);
            completed.Add(prefix);
        }
        await CaptureStates(
            "remove-refresh",
            () => ShowRemoval([Model.Torrents[0]], DeletionMode.Recycle),
            (
                "same-line",
                dialog =>
                {
                    // The engine's news refreshes the open dialog, and a line
                    // that is built again then would flicker.
                    var text = Model.RemovalDraft.Downloaded.Text;
                    var line = CaptureElements(dialog).OfType<TextBlock>().First(block => block.Text == text);
                    Model.RemovalDraft.Refresh();
                    dialog.UpdateLayout();
                    if (!CaptureElements(dialog).Contains(line))
                    {
                        throw new InvalidOperationException(
                            "Refreshing Remove built its result line again."
                        );
                    }
                }
            )
        );
        outcomes.Add(new { journey = "dialog layouts", scope = "Rendered dialogs; no command was sent" });
    }

    // Opens one tooltip of each form: a line, facts, and facts under a name.
    private async Task CaptureTips(string prefix)
    {
        var text = Model.Text;
        var rate = text.Get("window", "download_rate")
            + "\n"
            + text.Format("window", "rate_limit", text.SpeedLimit(10_000_000))
            + "\n"
            + text.Format("window", "rate_source", text.Get("settings", "speed"));
        (string Key, string Tip)[] tips =
        [
            ("line", text.Get("window", "clear_filters_tip")),
            ("rate", rate),
            ("proxy", text.Get("settings", "proxy_type_tip")),
            ("reset", text.Get("request_protection", "reset_hint")),
            ("account", text.Format("account", "shared_key_hint", "TMDB")),
            ("telemetry", text.Get("about", "telemetry_hint")),
        ];
        var previous = ToolTipService.GetToolTip(ThemeButton);
        try
        {
            foreach (var (key, content) in tips)
            {
                var tip = new ToolTip { Content = content };
                ToolTipService.SetToolTip(ThemeButton, tip);
                tip.IsOpen = true;
                await CapturePage(prefix + "tip-" + key);
                tip.IsOpen = false;
            }
        }
        finally
        {
            ToolTipService.SetToolTip(ThemeButton, previous);
        }
    }

    private async Task CaptureFileLayouts(string prefix)
    {
        var torrents = Model.Torrents.OrderBy(torrent => torrent.SavePath).ThenBy(torrent => torrent.Name).ToArray();
        long[] sizes = [8_640_000_000, 1_730_000_000, 412_000_000, 412_000_000, 6_120_000_000];
        foreach (var (torrent, size) in torrents.Zip(sizes))
            CaptureSet(torrent, nameof(Torrent.Size), size);
        var movies = torrents.Where(torrent => torrent.SavePath.EndsWith("Movies")).ToArray();
        var shared = torrents.First(torrent => torrent.SavePath.EndsWith("Music"));
        var separate = torrents.Where(torrent => !torrent.SavePath.EndsWith("Music")).ToArray();
        var removal = Model.RemovalDraft;
        void Tick(bool files, bool torrentFiles)
        {
            removal.DeleteDownloaded = files;
            removal.DeleteTorrentFiles = torrentFiles;
        }
        void Preview(long recycled, long permanent)
        {
            var reply = JsonSerializer.SerializeToElement(
                new
                {
                    recycle = new { files = recycled > 0 ? 3 : 0, bytes = recycled },
                    permanent = new { files = permanent > 0 ? 2 : 0, bytes = permanent },
                    unknown = new { files = 0, bytes = 0 },
                    torrents_without_bin = Array.Empty<string>(),
                }
            );
            var read = typeof(RemovalDraft).GetMethod("ReadPreview", BindingFlags.Static | BindingFlags.NonPublic)!;
            CaptureSet(removal, "_preview", read.Invoke(null, [reply]));
            removal.Refresh();
        }
        await CaptureStates(
            prefix + "remove-one",
            () => ShowRemoval([movies[0]], DeletionMode.Recycle),
            ("kept", _ => Tick(false, false)),
            ("recycled", _ => { Preview(8_640_000_000, 0); Tick(true, true); }),
            ("partly-permanent", _ => Preview(1_600_000_000, 7_040_000_000)),
            ("permanent", _ => Preview(0, 8_640_000_000))
        );
        await CaptureStates(
            prefix + "remove-shared",
            () => ShowRemoval([shared], DeletionMode.Recycle),
            ("kept", _ => Tick(false, false)),
            ("recycled", _ => { Preview(412_000_000, 0); Tick(true, false); })
        );
        await CaptureStates(
            prefix + "remove-folders",
            () => ShowRemoval(separate, DeletionMode.Permanent),
            ("shift", _ => Tick(true, true))
        );
        await CaptureStates(
            prefix + "remove-folder",
            () => ShowRemoval(movies, DeletionMode.Recycle),
            ("kept", _ => Tick(false, false))
        );
        var move = Model.MoveDraft;
        void Refuse()
        {
            CaptureSet(move, "_destinationFailure", new CommandException("invalid_destination", null, "move"));
            move.Refresh();
        }
        await CaptureStates(
            prefix + "move-one",
            () => ShowMove([movies[0]], destination: @"D:\Media\Movies"),
            ("refused", _ => Refuse()),
            (
                "conflict",
                _ =>
                {
                    CaptureSet(move, "_destinationFailure", null);
                    CaptureSet(move, "Failure", new CommandException("destination_conflict", null, "move"));
                    move.Refresh();
                }
            )
        );
        await CaptureStates(prefix + "move-shared", () => ShowMove([shared], destination: @"D:\Media\Music"));
        await CaptureStates(prefix + "move-several", () => ShowMove(separate, destination: @"D:\Media"));
        await CaptureStates(
            prefix + "download-one",
            () => ShowMove([movies[0]], download: true, destination: @"D:\Media\Movies")
        );
        await CaptureStates(
            prefix + "download-several",
            () => ShowMove(separate, download: true, destination: @"D:\Media")
        );
        move.Begin([movies[0]], destination: @"D:\Media\Collections\Documentaries and long names\Movies");
        await CaptureStates(
            prefix + "unfinished-move",
            () => AskDraft(move, (ClosePolicy.Ask)move.ClosePolicy)
        );
        await move.Discard();

        foreach (var (torrent, index) in separate.Select((torrent, index) => (torrent, index)))
            CaptureSet(torrent, nameof(Torrent.Question), new Question(1, index + 1, 900_000_000L * (index + 1)));
        try
        {
            await CaptureStates(prefix + "missing-one", () => ShowMissing([movies[0]]));
            await CaptureStates(prefix + "missing-several", () => ShowMissing(separate));
        }
        finally
        {
            foreach (var torrent in separate)
                CaptureSet(torrent, nameof(Torrent.Question), null);
        }
        await CaptureStates(
            prefix + "speed-one",
            () => ShowSpeedLimit([movies[0]]),
            (
                "invalid",
                dialog =>
                {
                    Model.SpeedLimit.Download = "fast";
                    CaptureInvoke(dialog);
                }
            )
        );
        await CaptureStates(prefix + "speed-several", () => ShowSpeedLimit(separate));
    }

    private async Task CaptureEditorLayouts(string prefix)
    {
        var proxy = Model.Settings.Proxy;
        await CaptureStates(
            prefix + "proxy",
            () => ShowProxy(),
            (
                "invalid",
                dialog =>
                {
                    proxy.TypeIndex = 1;
                    proxy.Host = string.Empty;
                    proxy.Port = "99999";
                    CaptureInvoke(dialog);
                }
            ),
            ("socks4", _ => { proxy.TypeIndex = 2; proxy.Host = "proxy.example"; proxy.Port = "1080"; })
        );
        var saveRan = false;
        // The dialog shows the error and stays open, so the call is recorded.
        Task Save(AccountInput input)
        {
            saveRan = true;
            throw new InvalidOperationException("The capture saves no account.");
        }
        await CaptureStates(
            prefix + "account-password",
            () =>
                ShowAccount(
                    new AccountDialog(
                        Model.Text,
                        "OpenSubtitles",
                        Access.Password,
                        true,
                        new AccountInput.SignedIn("harbor", null),
                        Save,
                        (_, _) => Task.CompletedTask
                    )
                ),
            ("incomplete", dialog => CaptureInvoke(dialog))
        );
        await CaptureStates(
            prefix + "account-key",
            () =>
                ShowAccount(
                    new AccountDialog(Model.Text, "TMDB", Access.Key, true, new AccountInput.OwnKey(new Secret.Typed("")), Save)
                ),
            ("incomplete", dialog => CaptureInvoke(dialog))
        );
        if (saveRan)
            throw new InvalidOperationException("An account dialog saved incomplete input.");
    }

    private async Task CaptureSearchLayouts(string prefix, Acquisition subtitles)
    {
        var video = new Entry(
            1,
            @"D:\Media\Movies\Example.Documentary.2024.2160p.WEB-DL.H.265-SAMPLE.mkv",
            "Example.Documentary.2024.2160p.WEB-DL.H.265-SAMPLE.mkv",
            8_640_000_000
        )
        {
            Kind = FileKind.Video,
            Title = "Example Documentary",
            Year = 2024,
        };
        var hold = new RequestBlockedException(
            new RequestBlock(RequestBlockKind.RemoteWait, DateTimeOffset.Now.AddMinutes(40))
        );
        var candidates = Enumerable
            .Range(1, 9)
            .Select(index => $"Example.Documentary.2024.{(index % 2 == 0 ? "1080p.BluRay.x264" : "2160p.WEB-DL.H.265")}-GROUP{index}")
            .Select(name => new SubtitleCandidate("en", name, name, name))
            .ToArray();
        // A choice made before the dialog opens keeps it from searching.
        var choice = new ChoiceDraft(Model.Text, subtitles, video.EntryId, video.Name);
        CaptureSet(choice, "Candidates", candidates);
        CaptureSet(choice, "_choice", candidates[1]);
        void ShowChoice(SubtitleCandidate[]? found, Exception? failure)
        {
            CaptureSet(choice, "Candidates", found);
            CaptureSet(choice, "_failure", failure);
            CaptureRaise(choice);
        }
        await CaptureStates(
            prefix + "subtitle",
            () => ChooseSubtitle(video, new ChoiceDialog(choice)),
            ("chosen", dialog => CaptureElements(dialog).OfType<ListView>().Single().SelectedIndex = 1),
            ("refused", _ => ShowChoice(candidates, new SubtitleException(SubtitleFailure.Unavailable))),
            ("empty", _ => ShowChoice([], null)),
            ("held", _ => ShowChoice(null, hold)),
            ("failed", _ => ShowChoice(null, new SubtitleException(SubtitleFailure.Unavailable))),
            (
                "searching",
                _ =>
                {
                    CaptureSet(choice, "_request", new CancellationTokenSource());
                    ShowChoice(null, null);
                }
            )
        );
        var source = Model.Library.OnlineProviders[0];
        var matches = Enumerable
            .Range(0, 8)
            .Select(index => new VideoChoice("capture", $"{index}", VideoKind.Movie, index == 2
                ? "Example Documentary: The Complete Collection of Northern Islands, Harbors and Ferry Routes"
                : $"Example Documentary {index + 1}")
            {
                Year = index == 5 ? null : 2024 - index,
            })
            .ToArray();
        var metadata = new MetadataDraft(Model.Library, video, source);
        CaptureSet(metadata, "Choices", matches);
        CaptureSet(metadata, "_choice", matches[1]);
        void ShowMatches(VideoChoice[]? found, Exception? failure)
        {
            CaptureSet(metadata, "Choices", found);
            CaptureSet(metadata, "_failure", failure);
            CaptureRaise(metadata);
        }
        await CaptureStates(
            prefix + "metadata",
            () => FetchMetadata(new MetadataDialog(metadata)),
            ("chosen", dialog => CaptureElements(dialog).OfType<ListView>().Single().SelectedIndex = 1),
            ("broadened", _ => { CaptureSet(metadata, "IsBroadened", true); CaptureRaise(metadata); }),
            ("empty", _ => ShowMatches([], null)),
            ("not-searched", _ => ShowMatches(null, null)),
            ("route", _ => ShowMatches(null, new RouteException(new InvalidOperationException()) { Provider = source })),
            ("held", _ => ShowMatches(null, hold)),
            ("invalid-year", dialog => CaptureElements(dialog).OfType<TextBox>().First(box => box.Name == "Year").Text = "20")
        );
        RequestBlock?[] waits = [null, null, null, null, new(RequestBlockKind.RemoteWait, DateTimeOffset.Now.AddMinutes(40))];
        var plan = waits
            .Select((wait, index) => new VideoFetch(video, index < 3 ? ProviderAnswer.Unasked : ProviderAnswer.NotFound, wait))
            .ToArray();
        await CaptureStates(
            prefix + "metadata-batch",
            () =>
                Interact(async interaction =>
                {
                    var content = new BatchDialog(Model.Library, source, plan, 40);
                    await ShowEditor(interaction, new Dialog { Content = content }, content, content.RefreshText);
                    return true;
                })
        );
        await CaptureStates(prefix + "subtitle-batch", () => DownloadSubtitles(new HashSet<long> { 1, 2 }));
    }

    // Opens a dialog, captures it as it opens and after each change, and
    // closes it as Cancel does.
    private async Task CaptureStates(
        string name,
        Func<Task> open,
        params (string Name, Action<Dialog> Show)[] states
    )
    {
        var closed = open();
        for (var wait = 0; _interaction?.Dialog?.IsLoaded != true; wait++)
        {
            if (wait == 200 || closed.IsCompleted)
                throw new InvalidOperationException($"The {name} dialog did not open.");
            await Task.Delay(50);
        }
        var dialog = _interaction!.Dialog!;
        try
        {
            await CaptureUi(name);
            foreach (var state in states)
            {
                state.Show(dialog);
                await CaptureUi(name + "-" + state.Name);
                if (closed.IsCompleted)
                    throw new InvalidOperationException(
                        $"The {name} dialog closed in its {state.Name} state."
                    );
            }
        }
        finally
        {
            dialog.Hide();
            await closed;
        }
    }

    // Sets state that only the engine or a website gives.
    private static void CaptureSet(object owner, string member, object? value)
    {
        const BindingFlags Own =
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        for (var type = owner.GetType(); type is not null; type = type.BaseType)
        {
            if (type.GetProperty(member, Own) is { } property)
            {
                property.SetValue(owner, value);
                return;
            }
            if (type.GetField(member, Own) is { } field)
            {
                field.SetValue(owner, value);
                return;
            }
        }
        throw new InvalidOperationException($"{owner.GetType().Name} has no {member}.");
    }

    // Tells the dialog that its draft changed.
    private static void CaptureRaise(object draft)
    {
        var raise = draft.GetType().GetMethod("Raise", BindingFlags.Instance | BindingFlags.NonPublic)!;
        raise.Invoke(draft, raise.GetParameters().Length == 0 ? [] : [string.Empty]);
    }
}
