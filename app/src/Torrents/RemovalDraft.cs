using System.Text.Json;
using Syno.TinyTorrent.Shared;
using Syno.TinyTorrent.Shared.Engine;
using Syno.TinyTorrent.Shell;

namespace Syno.TinyTorrent.Torrents;

// The Remove torrents dialog. The key that opened it chose the deletion mode,
// so the consequence line states it instead of asking, and the check boxes
// start as the person last submitted them.
public sealed class RemovalDraft : FileDraft
{
    private DeletionMode _deletion;
    private bool _deleteDownloaded;
    private bool _deleteTorrentFiles;

    // Where Recycle Bin mode sends the downloaded files, as the engine
    // answered once when the removal began; null in Shift mode, and after a
    // failed read. One answer serves the line under the check boxes, the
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
            Segoe.Trash2,
            new DialogButton(
                Text.Get("commands", "remove"),
                Segoe.ListX,
                Text.Get(
                    "remove",
                    !DeletesFiles ? "tip"
                        : DeletesPermanently ? "delete_tip"
                        : "recycle_tip"
                )
            )
        );
    public DialogPreference Confirmation { get; }
    public FolderGroup[] Folders { get; private set; } = [];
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
    // that cannot be recycled, and the line under the check boxes says so
    // first. Without the engine's answer the person is not told, so the
    // engine keeps them.
    public bool DeletesUnrecyclable =>
        Recycles && DeleteDownloaded && _preview is { Unrecyclable.Count: > 0 };

    // Every downloaded file would go permanently: Shift chose it, or none can
    // go to the Recycle Bin. The key and the engine's answer decide it, not
    // the check box, so the label does not change under a click.
    private bool DownloadsGoPermanently =>
        !Recycles || _preview is { Recycle.Count: 0, Unrecyclable.Count: > 0 };

    // A magnet has no .torrent file, so that check box shows only when a
    // selected torrent has one.
    public bool HasTorrentFiles => TorrentFileCount > 0;
    private int TorrentFileCount => Locations.Count(torrent => torrent.TorrentFile.Length > 0);
    private bool Recycles => _deletion == DeletionMode.Recycle;

    private long DownloadedBytes => Locations.Sum(torrent => Selected(torrent).Size);
    private long TorrentFileBytes => Locations.Sum(torrent => torrent.TorrentFileSize);
    public string DownloadedText =>
        Text.Get("remove", DownloadsGoPermanently ? "files_permanently" : "files");
    // All the files the check box names, in both modes: the line under it
    // says which of them can go to the Recycle Bin.
    public string DownloadedSize => Text.Format("remove", "size", Text.Bytes(DownloadedBytes));
    public string TorrentFilesText =>
        TorrentFileCount == Locations.Length
            ? Text.FormatCount("remove", "torrent_files", TorrentFileCount)
            : Text.Format("remove", "some_torrent_files", TorrentFileCount, Locations.Length);
    public string TorrentFilesSize => Text.Format("remove", "size", Text.Bytes(TorrentFileBytes));

    // The line under the check boxes says what Remove does to the files, so
    // the person need not know which key chose the deletion mode.
    private bool DeletesTorrentFiles => DeleteTorrentFiles && HasTorrentFiles;
    private bool DeletesFiles => DeleteDownloaded || DeletesTorrentFiles;
    private bool DeletesPermanently => DeletesFiles && (!Recycles || DeletesUnrecyclable);
    public string ConsequenceGlyph =>
        !DeletesFiles ? Segoe.Info
        : DeletesPermanently ? Segoe.TriangleAlert
        : Segoe.Trash2;

    // The part of the line that the key did not ask for: Delete asks for the
    // Recycle Bin. It comes first and takes the caution colour; it is empty
    // otherwise. The engine's sizes leave out the files other torrents use.
    public string UnrecyclableConsequence =>
        DeletesUnrecyclable && _preview is { } preview
            ? Text.Format("remove", "deletes", Text.Bytes(preview.Unrecyclable.Bytes))
            : string.Empty;

    // The rest of the line, in grey: what the key asked for, or that no files
    // are deleted.
    public string ExpectedConsequence
    {
        get
        {
            if (!DeletesFiles)
                return Text.FormatCount("remove", "keeps_files", Locations.Length);
            var torrentFileBytes = DeletesTorrentFiles ? TorrentFileBytes : 0;
            if (DeletesUnrecyclable && _preview is { } preview)
            {
                var gap = Text.Get("remove", "sentence_gap");
                if (preview.Recycle.Count > 0)
                {
                    var recycled = Text.Bytes(preview.Recycle.Bytes + torrentFileBytes);
                    return gap + Text.Format("remove", "recycles", recycled);
                }
                return DeletesTorrentFiles
                    ? gap + Text.FormatCount("remove", "recycles_torrent_files", TorrentFileCount)
                    : string.Empty;
            }
            // The engine keeps the files other torrents use, so the total
            // would overstate what goes.
            if (DeleteDownloaded && HasShared)
                return Text.Get(
                    "remove",
                    Recycles ? "recycles_except_shared" : "deletes_except_shared"
                );
            var size = Text.Bytes((DeleteDownloaded ? DownloadedBytes : 0) + torrentFileBytes);
            return !Recycles ? Text.Format("remove", "deletes", size)
                : DeleteDownloaded ? Text.Format("remove", "recycles", size)
                : Text.FormatCount("remove", "recycles_torrent_files", TorrentFileCount);
        }
    }

    // The whole line, for screen readers.
    public string Consequence => UnrecyclableConsequence + ExpectedConsequence;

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
        Folders = [];
        Confirmation.NeverShow = false;
        _preview = null;
    }

    private protected override void RefreshItems()
    {
        base.RefreshItems();
        Folders = Locations
            .GroupBy(torrent => torrent.SavePath, FolderComparer.Instance)
            .Select(folder => new FolderGroup(folder.Key, folder.Select(Selected).ToArray()))
            .ToArray();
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

// The selected torrents saved in one folder, as Remove torrents lists them.
public sealed record FolderGroup(string Folder, Torrent[] Torrents);
