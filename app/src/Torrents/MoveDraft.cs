using Syno.TinyTorrent.Shared;
using Syno.TinyTorrent.Shared.Engine;
using Syno.TinyTorrent.Shell;

namespace Syno.TinyTorrent.Torrents;

// The Move files dialog: a destination for the selected torrents and, when
// other torrents use the same files, whether they move too.
public sealed class MoveDraft : FileDraft
{
    private string _destination = string.Empty;
    private string _original = string.Empty;
    private bool _includeShared;
    public bool IsDownload { get; private set; }

    // The engine refuses a folder, so a refused folder shows under the field
    // until the person changes it.
    private Exception? _destinationFailure;

    // The shared-file choice needs the scope, so the dialog waits while it reads.
    public override bool IsPending => base.IsPending || IsReading;
    public override bool HasDraft =>
        HasDestination && (Destination != _original || IncludeShared);
    public override bool CanSubmit =>
        CanSend && IsLoaded && HasDestination && (IsDownload || !HasShared || IncludeShared);
    public override ClosePolicy ClosePolicy =>
        new ClosePolicy.Ask(IsDownload ? "download" : "move", Glyph, () => Destination, () => SubmitText)
        {
            IsFolder = true,
        };

    public override DialogLabels Labels =>
        new(
            Text.FormatCount("file_action", IsDownload ? "download_title" : "move_title", Locations.Length),
            Glyph,
            new DialogButton(
                SubmitText,
                Glyph,
                Text.Get("file_action", IsDownload ? "download_tip" : "move_tip")
            )
        )
        {
            Subject = Subject,
            SubjectDetail = Total,
        };
    private string Glyph => IsDownload ? Segoe.Download : Segoe.FolderInput;
    private string SubmitText => Text.Get("file_action", IsDownload ? "download" : "move");
    public bool ShowsShared => !IsDownload && HasShared;
    public bool HasDestination => !string.IsNullOrWhiteSpace(Destination);

    // Set download folder's title already gives the count.
    private string Total =>
        !ShowsList || IsDownload
            ? SizeText
            : Text.Format(
                "units",
                "detail",
                Text.FormatCount("window", "torrents", Torrents.Length),
                SizeText
            );

    // The From row says where the torrents are.
    private protected override bool GroupsByFolder => false;
    public string IncludeText =>
        Text.FormatCount("file_action", "include_shared", SharedNames.Length);
    public string DestinationError =>
        _destinationFailure is { } failure ? Text.Error(failure) : string.Empty;

    // The error takes the note's line.
    public string DestinationNote =>
        IsDownload && _destinationFailure is null
            ? Text.Get("file_action", "download_note")
            : string.Empty;

    private protected override string FailedKey => IsDownload ? "failed_redownload" : "failed_move";

    // Move cannot submit without the scope, so a failed read shows. Remove
    // does not need the scope and hides it.
    public override bool ShowsScopeError => ScopeFailure is not null;
    public string Destination
    {
        get => _destination;
        set
        {
            if (_destination == value)
                return;
            _destination = value;
            _destinationFailure = null;
            Failure = null;
            Refresh();
        }
    }
    public bool IncludeShared
    {
        get => _includeShared;
        set
        {
            if (_includeShared == value)
                return;
            _includeShared = value;
            Refresh();
        }
    }

    internal MoveDraft(MainViewModel owner, PipeClient client)
        : base(owner, client) { }

    // The destination starts at a move the engine has not finished.
    internal void Begin(Torrent[] torrents, bool download = false, string? destination = null)
    {
        Load(torrents);
        IsDownload = download;
        _destination = destination ??
            torrents
                .Select(torrent => torrent.MoveDestination)
                .FirstOrDefault(path => path.Length > 0)
            ?? string.Empty;
        _original = _destination;
        _includeShared = false;
        _destinationFailure = null;
        Refresh();
    }

    private protected override async Task<bool> Send()
    {
        var selection = TorrentIds;
        var destination = Destination;
        var download = IsDownload;
        var torrentIds = IncludeShared
            ? selection.Concat(SharedLocations.Select(torrent => torrent.TorrentId)).ToArray()
            : selection;
        _destinationFailure = null;
        try
        {
            await Client.Send("check_destination", new { destination }, Requester.Window);
            if (selection != TorrentIds)
                return false;
            if (download)
                await Owner.SetDownloadFolder(torrentIds, destination);
            else
                await Client.Send("move", new { torrent_ids = torrentIds, destination }, Requester.Person);
        }
        catch (Exception) when (selection != TorrentIds)
        {
            return false;
        }
        catch (Exception error) when (error is CommandException { Reason: EngineFailure.Destination })
        {
            _destinationFailure = error;
            return false;
        }
        if (!download)
            Owner.Notifications.AnnounceAccepted("commands", "move");
        return true;
    }

    private protected override void Clear()
    {
        _destination = string.Empty;
        IsDownload = false;
        _original = string.Empty;
        _includeShared = false;
        _destinationFailure = null;
    }
}
