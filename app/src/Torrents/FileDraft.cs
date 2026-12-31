using System.ComponentModel;
using System.Text.Json;
using Syno.TinyTorrent.Shared;
using Syno.TinyTorrent.Shared.Engine;
using Syno.TinyTorrent.Shell;

namespace Syno.TinyTorrent.Torrents;

// What Move, Remove and the question about lost files share: the selected
// torrents, the file scope the engine reads for them, and the submit that
// sends one command. Each subclass owns its own input and command.
public abstract class FileDraft : IDraft
{
    // How long a dialog waits for the sizes of the .torrent files. A drive that
    // sleeps or a share that does not answer holds them for seconds.
    private static readonly TimeSpan MeasureLimit = TimeSpan.FromMilliseconds(300);

    private string[] _torrentIds = [];
    private Dictionary<string, Torrent> _selection = [];
    private bool _reading;
    private bool _submitting;
    public virtual bool IsPending => _submitting;
    public abstract bool HasDraft { get; }
    public abstract bool CanSubmit { get; }
    public abstract ClosePolicy ClosePolicy { get; }
    public abstract DialogLabels Labels { get; }
    public bool CanEdit => Owner.CanEdit && !IsPending;
    public bool CanRefresh => CanEdit && !_reading && _torrentIds.Length > 0;
    public bool HasShared => SharedLocations.Length > 0;
    public Torrent[] Torrents { get; private set; } = [];

    // The listed torrents. Each of several folders heads its own group.
    public FolderGroup[] Groups { get; private set; } = [];

    // One torrent's name stands in the title, so only several are listed.
    public bool ShowsList => Torrents.Length > 1;
    private protected string Subject => Torrents is [var only] ? only.Name : string.Empty;

    // The torrents' folders, each once.
    private protected string[] SavePaths { get; private set; } = [];

    // The one folder that holds the torrents, or null when they are in several.
    public string? Folder => SavePaths is [var only] ? only : null;
    public string FolderText => Folder ?? Text.Get("file_action", "multiple_locations");

    // Where the listed torrents are, for the line under the title.
    private protected string ListedFolders =>
        !ShowsList ? string.Empty
        : Folder ?? Text.Format("file_action", "folders", SavePaths.Length);

    // Whether the bar shows a failed scope read, which Refresh retries. A
    // submit error shows without Refresh, because reading again cannot clear it.
    public virtual bool ShowsScopeError => false;

    // The title over Message.
    public string FailureTitle =>
        ShowsScopeError
            ? Text.Get("file_action", "unread")
            : Text.Get("notifications", FailedKey);
    private protected virtual string FailedKey => "failed";
    public string Message =>
        (ShowsScopeError ? ScopeFailure : Failure) is { } failure
            ? Text.Error(failure)
            : string.Empty;
    public bool HasError => Message.Length > 0;
    public event PropertyChangedEventHandler? PropertyChanged;

    private protected FileDraft(MainViewModel owner, PipeClient client)
    {
        Owner = owner;
        Client = client;
    }

    private protected MainViewModel Owner { get; }
    private protected PipeClient Client { get; }
    private protected Strings Text => Owner.Text;
    private protected string[] TorrentIds => _torrentIds;

    // What every submit needs; each subclass adds its own input's checks.
    private protected bool CanSend => Owner.CanSave && !IsPending && _torrentIds.Length > 0;
    private protected FileLocation[] Locations { get; private set; } = [];

    // The other torrents that use the selected torrents' files.
    private protected FileLocation[] SharedLocations { get; private set; } = [];

    // Kept, because a new array would make the bound list build its rows again.
    public string[] SharedNames { get; private set; } = [];

    // The last submit's error, until the input changes or a submit succeeds.
    internal Exception? Failure { get; private protected set; }

    // The last scope read's error, until a read succeeds.
    private protected Exception? ScopeFailure { get; private set; }
    private protected bool IsLoaded { get; private set; }
    private protected bool IsReading => _reading;
    private protected virtual bool MeasuresSources => false;

    // Starts a new dialog for these torrents; the subclass then sets its own
    // input and refreshes.
    private protected void Load(Torrent[] torrents)
    {
        _torrentIds = torrents.Select(torrent => torrent.TorrentId).ToArray();
        _selection = torrents.ToDictionary(torrent => torrent.TorrentId);
        Locations = torrents
            .Select(torrent => new FileLocation(
                torrent.TorrentId,
                torrent.Name,
                torrent.SavePath,
                string.Empty
            ))
            .ToArray();
        RefreshItems();
        Share([]);
        IsLoaded = false;
        _reading = false;
        Failure = null;
        ScopeFailure = null;
    }

    public async Task RefreshScope()
    {
        if (!CanRefresh)
            return;
        var torrentIds = _torrentIds;
        _reading = true;
        Refresh();
        try
        {
            var scope = await Client.Send(
                "file_scope",
                new { torrent_ids = torrentIds },
                Requester.Window
            );
            var torrents = ReadLocations(scope.GetProperty("torrents"));
            if (MeasuresSources)
            {
                var measuring = Task.Run(() => MeasureTorrentFiles(torrents));
                if (await Task.WhenAny(measuring, Task.Delay(MeasureLimit)) == measuring)
                    torrents = await measuring;
            }
            if (torrentIds != _torrentIds)
                return;
            var changed = !Locations
                .Select(torrent => (torrent.TorrentId, torrent.SavePath))
                .SequenceEqual(torrents.Select(torrent => (torrent.TorrentId, torrent.SavePath)));
            Locations = torrents;
            if (changed)
                RefreshItems();
            Share(ReadLocations(scope.GetProperty("shared")));
            IsLoaded = true;
            ScopeFailure = null;
        }
        catch (Exception error)
        {
            if (torrentIds == _torrentIds)
            {
                IsLoaded = false;
                ScopeFailure = error;
            }
        }
        finally
        {
            if (torrentIds == _torrentIds)
            {
                _reading = false;
                Refresh();
            }
        }
    }

    public Task<bool> Submit() => Submit(Send);

    // Runs a submit's command, Send or another answer's: the draft is pending
    // while it runs, and a failure stays as its error.
    private protected async Task<bool> Submit(Func<Task<bool>> send)
    {
        if (!CanSubmit)
            return false;
        _submitting = true;
        Refresh();
        try
        {
            var accepted = await send();
            Failure = null;
            return accepted;
        }
        catch (Exception error)
        {
            Failure = error;
            return false;
        }
        finally
        {
            _submitting = false;
            Refresh();
        }
    }

    // False when the engine refuses the person's input, which the subclass
    // then shows beside that input.
    private protected abstract Task<bool> Send();

    public Task Discard()
    {
        _torrentIds = [];
        _selection = [];
        Locations = [];
        RefreshItems();
        Share([]);
        _reading = false;
        ScopeFailure = null;
        Clear();
        Refresh();
        return Task.CompletedTask;
    }

    // Drops the subclass's input, as Discard drops the selection.
    private protected abstract void Clear();

    public void Stop() { }

    internal virtual void Refresh() =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));

    private void RefreshItems()
    {
        Torrents = Locations.Select(Selected).ToArray();
        var folders = Locations
            .GroupBy(torrent => torrent.SavePath, FolderComparer.Instance)
            .ToArray();
        SavePaths = folders.Select(folder => folder.Key).ToArray();
        Groups =
            GroupsByFolder && folders.Length > 1
                ? folders.Select(folder => new FolderGroup(folder.Key, Rows(folder))).ToArray()
                : [new FolderGroup(string.Empty, Rows(Locations))];

        object[] Rows(IEnumerable<FileLocation> torrents) =>
            torrents.Select(torrent => Row(Selected(torrent))).ToArray();
    }

    private protected virtual bool GroupsByFolder => true;

    // What the list shows for a torrent.
    private protected virtual object Row(Torrent torrent) => torrent;

    private void Share(FileLocation[] torrents)
    {
        SharedLocations = torrents;
        SharedNames = torrents.Select(torrent => torrent.Name).ToArray();
    }

    private protected string SizeText => Text.Bytes(Torrents.Sum(torrent => torrent.Size));

    private Torrent Selected(FileLocation torrent) => _selection[torrent.TorrentId];

    private static FileLocation[] ReadLocations(JsonElement rows) =>
        rows.EnumerateArray()
            .Select(row => new FileLocation(
                row.GetProperty("torrent_id").GetString()!,
                row.GetProperty("name").GetString()!,
                row.GetProperty("save_path").GetString()!,
                row.GetProperty("torrent_file").GetString()!
            ))
            .ToArray();

    // The engine records each .torrent path without reading the disk. A file
    // that has gone since leaves nothing to delete, so it does not count.
    private static FileLocation[] MeasureTorrentFiles(FileLocation[] torrents) =>
        torrents
            .Select(torrent =>
                torrent.TorrentFile.Length > 0
                && new FileInfo(torrent.TorrentFile) is { Exists: true } file
                    ? torrent with
                    {
                        TorrentFileSize = file.Length,
                    }
                    : torrent with
                    {
                        TorrentFile = string.Empty,
                    }
            )
            .ToArray();

    // TorrentFile is the .torrent file the torrent was added from; empty for a
    // magnet, for a file that was measured and has gone, and until the scope is
    // read. Its size is null until it is measured.
    private protected sealed record FileLocation(
        string TorrentId,
        string Name,
        string SavePath,
        string TorrentFile,
        long? TorrentFileSize = null
    );
}

// The rows of the torrents saved in one folder. The heading is empty when the
// folder does not head them.
public sealed record FolderGroup(string Heading, object[] Rows);
