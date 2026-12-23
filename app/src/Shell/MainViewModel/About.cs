using System.ComponentModel;
using System.Diagnostics;
using Syno.TinyTorrent.Shared;

namespace Syno.TinyTorrent.Shell;

public sealed partial class MainViewModel
{
    private long? _engineMemory;
    private long? _uiMemory;
    private long? _memoryChecked;
    private Task? _memoryRead;

    public bool HasUpdate => Updates.HasUpdate;
    public string UpdateText => Text.Get("about", "check");

    private bool CanCheckUpdates =>
        !_closed && IsRunning && Features.HasRoute;

    private void ObserveUpdates()
    {
        // Settings apply before the route does, so the snapshot starts a
        // check only after both.
        if (!_applyingSettings || !CanCheckUpdates)
            Updates.Observe(CanCheckUpdates);
    }

    public string AboutTitle => Text.Get("window", "title");
    public string AboutDescription => Text.Get("about", "description");
    public string AboutPromises => Text.Get("about", "promises");
    public string Version => App.Version.ToString();
    public string VersionText => Text.Format("about", "version", Version);
    internal bool IsAbout => Page is WindowPage.About or WindowPage.Credits;
    internal bool ShowsMemory => IsAbout || Settings.ShowMemory.ConfirmedOn == true;
    internal string EngineMemory =>
        IsConnected && _engineMemory is { } bytes ? Text.Bytes(bytes) : Strings.NoValue;
    internal string UiMemory => _uiMemory is { } bytes ? Text.Bytes(bytes) : Strings.NoValue;
    internal string LifetimeDownloaded =>
        IsRunning ? Text.Bytes(LifetimeTotals.Downloaded) : Strings.NoValue;
    internal string LifetimeUploaded =>
        IsRunning ? Text.Bytes(LifetimeTotals.Uploaded) : Strings.NoValue;

    private void ObserveMemory()
    {
        if (
            !ShowsMemory
            || _closed
            || _memoryRead is { IsCompleted: false }
            || _memoryChecked is { } checkedAt && Environment.TickCount64 - checkedAt < 2000
        )
            return;
        _memoryChecked = Environment.TickCount64;
        _memoryRead = ReadMemory();
    }

    private async Task ReadMemory()
    {
        var engine = _client.ProcessId;
        var sample = await Task.Run(() =>
            (Engine: Memory(engine), UI: Memory(Environment.ProcessId))
        );
        if (_closed || !ShowsMemory)
            return;
        _engineMemory = engine == _client.ProcessId ? sample.Engine : null;
        _uiMemory = sample.UI;
        Changed(nameof(EngineMemory));
        Changed(nameof(UiMemory));
    }

    private static long? Memory(int? id)
    {
        if (id is null)
            return null;
        try
        {
            using var process = Process.GetProcessById(id.Value);
            return process.WorkingSet64;
        }
        catch (Exception error)
            when (error is ArgumentException or InvalidOperationException or Win32Exception)
        {
            return null;
        }
    }
}
