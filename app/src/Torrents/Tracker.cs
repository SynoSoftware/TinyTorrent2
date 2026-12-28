using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using Syno.TinyTorrent.Shared;
using Syno.TinyTorrent.Shared.Engine;

namespace Syno.TinyTorrent.Torrents;

public sealed class Tracker : INotifyPropertyChanged
{
    private readonly Strings _text;
    private Endpoint[] _endpoints = [];
    public string Url { get; }
    public int Tier { get; private set; }
    public TrackerStatus Status { get; private set; }
    public bool IsError => Status == TrackerStatus.Error;
    public int SeedCount { get; private set; }
    public int LeecherCount { get; private set; }
    public int DownloadCount { get; private set; }
    public DateTimeOffset? NextAnnounce { get; private set; }
    public string Message { get; private set; } = string.Empty;
    public string StatusText => _text.Get(Status);
    public string StatusGlyph =>
        Status switch
        {
            TrackerStatus.Waiting => Syno.Segoe.Hourglass,
            TrackerStatus.Announcing => Syno.Segoe.RadioTower,
            TrackerStatus.Working => Syno.Segoe.CircleCheck,
            TrackerStatus.Error => Syno.Segoe.CircleX,
            TrackerStatus.Disabled => Syno.Segoe.CircleOff,
            _ => Syno.Segoe.CircleQuestionMark,
        };
    public string StatusHint =>
        _endpoints.Length == 0
            ? _text.Get("trackers", "endpoints_pending")
            : string.Join("\n", _endpoints.Select(Describe));
    public string DownloadsHint => _text.Get("trackers", "downloads_hint");
    public string NextHint => _text.Get("trackers", "next_hint");
    public string TierText => (Tier + 1).ToString(CultureInfo.CurrentCulture);
    public string SeedsText =>
        SeedCount < 0 ? Strings.NoValue : SeedCount.ToString("N0", CultureInfo.CurrentCulture);
    public string LeechersText =>
        LeecherCount < 0 ? Strings.NoValue : LeecherCount.ToString("N0", CultureInfo.CurrentCulture);
    public string DownloadsText =>
        DownloadCount < 0 ? Strings.NoValue : DownloadCount.ToString("N0", CultureInfo.CurrentCulture);
    public string NextText =>
        NextAnnounce is { } next
            ? next.LocalDateTime.ToString("T", CultureInfo.CurrentCulture)
            : Strings.NoValue;
    public event PropertyChangedEventHandler? PropertyChanged;

    internal Tracker(Strings text, JsonElement data)
    {
        _text = text;
        Url = data.GetProperty("url").GetString()!;
        Tier = data.GetProperty("tier").GetInt32();
        Status = ReadStatus(data.GetProperty("status"));
        SeedCount = data.GetProperty("seed_count").GetInt32();
        LeecherCount = data.GetProperty("leecher_count").GetInt32();
        DownloadCount = data.GetProperty("download_count").GetInt32();
        NextAnnounce = PipeClient.ReadTime(data.GetProperty("next_announce"));
        Message = data.GetProperty("message").GetString()!;
        _endpoints = data.GetProperty("endpoints").EnumerateArray()
            .Select(endpoint => new Endpoint(endpoint)).ToArray();
    }

    internal bool Update(Tracker data)
    {
        var changed = false;
        Tier = Set(Tier, data.Tier);
        Status = Set(Status, data.Status);
        SeedCount = Set(SeedCount, data.SeedCount);
        LeecherCount = Set(LeecherCount, data.LeecherCount);
        DownloadCount = Set(DownloadCount, data.DownloadCount);
        NextAnnounce = Set(NextAnnounce, data.NextAnnounce);
        Message = Set(Message, data.Message);
        if (!_endpoints.SequenceEqual(data._endpoints))
        {
            _endpoints = data._endpoints;
            changed = true;
        }
        if (changed)
            RefreshText();
        return changed;

        T Set<T>(T previous, T value)
        {
            changed |= !EqualityComparer<T>.Default.Equals(previous, value);
            return value;
        }
    }

    internal void RefreshText() =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));

    public override string ToString() => Url;

    private string Describe(Endpoint endpoint)
    {
        var summary = _text.Format(
            "trackers",
            "endpoint_hint",
            endpoint.Address,
            endpoint.Version.ToUpperInvariant(),
            _text.Get(endpoint.Status),
            endpoint.Failures
        );
        // The tab puts the message under the endpoint's status.
        return endpoint.Message.Length == 0 ? summary : summary + "\n\t" + endpoint.Message;
    }

    private static TrackerStatus ReadStatus(JsonElement data) =>
        data.GetString() switch
        {
            "waiting" => TrackerStatus.Waiting,
            "announcing" => TrackerStatus.Announcing,
            "working" => TrackerStatus.Working,
            "error" => TrackerStatus.Error,
            "disabled" => TrackerStatus.Disabled,
            _ => TrackerStatus.Unknown,
        };

    private sealed record Endpoint
    {
        public string Address { get; }
        public string Version { get; }
        public TrackerStatus Status { get; }
        public int Failures { get; }
        public string Message { get; }

        internal Endpoint(JsonElement data)
        {
            Address = data.GetProperty("address").GetString()!;
            Version = data.GetProperty("version").GetString()!;
            Status = ReadStatus(data.GetProperty("status"));
            Failures = data.GetProperty("failures").GetInt32();
            Message = data.GetProperty("message").GetString()!;
        }
    }
}
