using System.Text.Json;
using Syno.TinyTorrent.Shared;
using Syno.TinyTorrent.Shared.Engine;
using Syno.TinyTorrent.Shell;

namespace Syno.TinyTorrent.Torrents;

// The Remove torrents dialog. The key that opened it chose the deletion mode,
// so a line under each check box states the result instead of asking, and the
// check boxes start as the person last submitted them.
public sealed class RemovalDraft : FileDraft
{
    private DeletionMode _deletion;
    private bool _deleteDownloaded;
    private bool _deleteTorrentFiles;

    // Where Recycle Bin mode sends the downloaded files, as the engine
    // answered once when the removal began; null in Shift mode, and after a
    // failed read. One answer serves the line under the check box, the
    // command and the subtitles, so the deletion does what the line said.
    private Preview? _preview;

    // Closing the window drops a removal, so it holds no draft to resolve.
    public override bool HasDraft => false;
    private protected override bool MeasuresSources => true;

    // Removal does not need the scope, so a failed scope neither blocks it nor
    // shows an error: the dialog lists the save folders, and the engine still
    // keeps files that other torrents use.
    public override bool CanSubmit => CanSend;
    public override ClosePolicy ClosePolicy => new ClosePolicy.Discard();

    // The check boxes change what the button deletes, so its tooltip follows
    // them.
    public override DialogLabels Labels =>
        new(
            Text.FormatCount("remove", "title", Locations.Length),
            Act.Remove.Glyph,
            Act.Remove.Button(
                Text,
                Text.Get(
                    "remove",
                    !DeletesFiles ? "tip"
                        : DeletesPermanently ? "delete_tip"
                        : "recycle_tip"
                )
            )
        )
        {
            Subject = Subject,
            SubjectDetail = ListedFolders,
        };
    public DialogPreference Confirmation { get; }
    public bool DeleteDownloaded
    {
        get => _deleteDownloaded;
        set
        {
            if (_deleteDownloaded == value)
                return;
            _deleteDownloaded = value;
            Failure = null;
            Refresh();
        }
    }
    public bool DeleteTorrentFiles
    {
        get => _deleteTorrentFiles;
        set
        {
            if (_deleteTorrentFiles == value)
                return;
            _deleteTorrentFiles = value;
            Refresh();
        }
    }

    // As in File Explorer, Delete deletes permanently the downloaded files
    // that cannot be recycled, and the line under the check box says so
    // first. Without the engine's answer the person is not told, so the
    // engine keeps them.
    public bool DeletesUnrecyclable =>
        Recycles && DeleteDownloaded && _preview is { Unrecyclable.Count: > 0 };

    // A magnet has no .torrent file, so that check box shows only when a
    // selected torrent has one.
    public bool HasTorrentFiles => TorrentFileCount > 0;
    private int TorrentFileCount => Locations.Count(torrent => torrent.TorrentFile.Length > 0);
    private bool Recycles => _deletion == DeletionMode.Recycle;

    public string DownloadedText => Text.Get("remove", "files");

    // All the files the check box names, in both modes: the line under it
    // says which of them can go to the Recycle Bin.
    public string DownloadedSize => SizeText;
    public string TorrentFilesText =>
        TorrentFileCount == Locations.Length
            ? Text.FormatCount("remove", "torrent_files", TorrentFileCount)
            : Text.Format("remove", "some_torrent_files", TorrentFileCount, Locations.Length);

    // Empty when the disk did not answer in time, which leaves every size out.
    public string TorrentFilesSize =>
        Locations.Any(torrent => torrent is { TorrentFile.Length: > 0, TorrentFileSize: null })
            ? string.Empty
            : Text.Bytes(Locations.Sum(torrent => torrent.TorrentFileSize ?? 0));
    private bool DeletesTorrentFiles => DeleteTorrentFiles && HasTorrentFiles;
    private bool DeletesFiles => DeleteDownloaded || DeletesTorrentFiles;
    private bool DeletesPermanently => DeletesFiles && (!Recycles || DeletesUnrecyclable);

    public RemovalResult Downloaded =>
        !DeleteDownloaded ? Kept
        : !Recycles ? Permanent
        : DeletesUnrecyclable && _preview is { } preview ? Unrecyclable(preview)
        : Recycled;
    public RemovalResult TorrentFiles =>
        !DeleteTorrentFiles ? Kept
        : !Recycles ? Permanent
        : Recycled;

    // The engine keeps the files other torrents use, which matters only while
    // the others go.
    public RemovalResult Shared =>
        DeleteDownloaded
            ? new(Segoe.Folder, Text.Get("remove", "shared_kept"))
            : new(string.Empty, string.Empty);

    private RemovalResult Kept => new(Segoe.Folder, Text.Get("remove", "kept"));
    private RemovalResult Recycled => new(Segoe.Trash2, Text.Get("remove", "recycled"));
    private RemovalResult Permanent => new(Segoe.TriangleAlert, Text.Get("remove", "permanently"));

    // The engine's sizes leave out the files other torrents use, so the line
    // gives a size when that is not the size beside the check box.
    private RemovalResult Unrecyclable(Preview preview)
    {
        var recycles = preview.Recycle.Count > 0;
        return new(
            Segoe.TriangleAlert,
            recycles
                ? Text.Format("remove", "and_recycled", Text.Bytes(preview.Recycle.Bytes))
                : string.Empty,
            recycles || HasShared
                ? Text.Format("remove", "size_permanently", Text.Bytes(preview.Unrecyclable.Bytes))
                : Text.Get("remove", "permanently")
        );
    }

    // The size and the lines under each check box, for screen readers.
    public string DownloadedHelp =>
        Lines(DownloadedSize, Downloaded.Line, HasShared ? Shared.Line : string.Empty);
    public string TorrentFilesHelp => Lines(TorrentFilesSize, TorrentFiles.Line);

    private static string Lines(params string[] lines) =>
        string.Join(Environment.NewLine, lines.Where(line => line.Length > 0));

    internal RemovalDraft(MainViewModel owner, PipeClient client)
        : base(owner, client)
    {
        Confirmation = new(owner.Settings.Save);
    }

    internal void Begin(Torrent[] torrents, DeletionMode deletion)
    {
        Load(torrents);
        Confirmation.NeverShow = false;
        _deletion = deletion;
        // Remove opens only from a command that needs the engine, which has
        // confirmed every setting by then.
        _deleteDownloaded = Owner.Settings.DeleteDownloaded.ConfirmedOn == true;
        _deleteTorrentFiles = Owner.Settings.DeleteTorrentFile.ConfirmedOn == true;
        _preview = null;
        Refresh();
    }

    // Asks the engine, once per removal, where Recycle Bin mode sends the
    // downloaded files. A reply for an earlier removal is dropped.
    internal async Task LoadPreview()
    {
        if (!Recycles)
            return;
        var torrentIds = TorrentIds;
        Preview? preview;
        try
        {
            preview = ReadPreview(
                await Client.Read("deletion_preview", new { torrent_ids = torrentIds })
            );
        }
        catch (Exception error)
        {
            System.Diagnostics.Debug.WriteLine($"Deletion preview failed: {error.Message}");
            preview = null;
        }
        if (torrentIds != TorrentIds)
            return;
        _preview = preview;
        Refresh();
    }

    private protected override async Task<bool> Send()
    {
        await Confirmation.Save(Owner.Settings.ConfirmDelete);
        await SaveChoices();
        var deleteSubtitles = DeleteDownloaded ? CaptureSubtitles() : null;
        var outcome = await Client.Send(
            DeleteDownloaded ? "delete_files" : "remove",
            new
            {
                torrent_ids = TorrentIds,
                deletion = !Recycles ? "permanent"
                    : DeletesUnrecyclable ? "recycle_or_permanent"
                    : "recycle",
                torrent_files = DeleteTorrentFiles,
            },
            Requester.Person
        );
        Owner.Notifications.AnnounceAccepted("commands", "remove");
        if (deleteSubtitles is not null)
        {
            _ = deleteSubtitles();
        }
        if (!DeleteDownloaded)
            return true;
        var count = outcome.GetProperty("kept_files");
        if (count.ValueKind == JsonValueKind.Number && count.TryGetInt32(out var kept) && kept > 0)
            Owner.Notifications.Announce(Text.FormatCount("file_action", "kept", kept));
        return true;
    }

    // The subtitles go as their torrent's files go. Those of a torrent whose
    // drive has no Recycle Bin, or is not known to have one, go only when the
    // line said that files are deleted permanently. Without an answer every
    // torrent counts as such a torrent, so no subtitle goes to a Recycle Bin
    // that would destroy it.
    private Func<Task>? CaptureSubtitles()
    {
        if (!Recycles)
            return Owner.CaptureSubtitles(TorrentIds, TorrentIds.ToHashSet(StringComparer.Ordinal));
        var withoutBin = _preview?.TorrentsWithoutBin ?? TorrentIds.ToHashSet(StringComparer.Ordinal);
        var torrentIds = TorrentIds
            .Where(torrentId => withoutBin.Contains(torrentId) ? DeletesUnrecyclable : DeleteDownloaded)
            .ToArray();
        return torrentIds.Length > 0 ? Owner.CaptureSubtitles(torrentIds, withoutBin) : null;
    }

    // Remove remembers the check boxes for the next removal; Cancel does not.
    private Task SaveChoices()
    {
        var settings = Owner.Settings;
        var choices = new Dictionary<string, bool>();
        if (DeleteDownloaded != settings.DeleteDownloaded.ConfirmedOn)
            choices[settings.DeleteDownloaded.Name] = DeleteDownloaded;
        if (DeleteTorrentFiles != settings.DeleteTorrentFile.ConfirmedOn)
            choices[settings.DeleteTorrentFile.Name] = DeleteTorrentFiles;
        return choices.Count > 0 ? settings.Save(choices) : Task.CompletedTask;
    }

    private protected override void Clear()
    {
        Confirmation.NeverShow = false;
        _preview = null;
    }

    // Files on a drive whose Recycle Bin is not known yet count as files that
    // cannot be recycled, so the line never promises a Recycle Bin that may
    // be missing.
    private static Preview ReadPreview(JsonElement reply)
    {
        var permanent = ReadTotal(reply.GetProperty("permanent"));
        var unknown = ReadTotal(reply.GetProperty("unknown"));
        return new(
            ReadTotal(reply.GetProperty("recycle")),
            new(permanent.Count + unknown.Count, permanent.Bytes + unknown.Bytes),
            reply
                .GetProperty("torrents_without_bin")
                .EnumerateArray()
                .Select(torrentId => torrentId.GetString()!)
                .ToHashSet(StringComparer.Ordinal)
        );
    }

    private static FileTotal ReadTotal(JsonElement total) =>
        new(total.GetProperty("files").GetInt64(), total.GetProperty("bytes").GetInt64());

    // The engine's deletion_preview: the downloaded files that go to the
    // Recycle Bin and those that cannot. TorrentsWithoutBin are the torrents
    // saved on a drive without a Recycle Bin, or not known to have one.
    private sealed record Preview(
        FileTotal Recycle,
        FileTotal Unrecyclable,
        IReadOnlySet<string> TorrentsWithoutBin
    );

    private readonly record struct FileTotal(long Count, long Bytes);
}

// What Remove does to the files of one check box, as the line under it says.
// The warning is the part that the key did not ask for: Delete asks for the
// Recycle Bin. It comes first and takes the caution colour.
public sealed record RemovalResult(string Glyph, string Text, string Warning = "")
{
    public bool HasWarning => Warning.Length > 0;
    public string Line => Warning + Text;
}
