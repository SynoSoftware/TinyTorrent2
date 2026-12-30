using System.ComponentModel;
using System.Text.Json;
using System.Windows.Input;
using Syno.TinyTorrent.Shared;
using Syno.TinyTorrent.Shared.Engine;
using Syno.TinyTorrent.Shell;

namespace Syno.TinyTorrent.Settings;

/// <summary>
/// TinyTorrent's registration with Windows: the handlers of torrent files and
/// magnet links, and the entry that starts it at sign-in. The engine reads and
/// writes the registry; this shows what the engine last observed and sends the
/// person's changes.
/// </summary>
public sealed class Registration : INotifyPropertyChanged
{
    private readonly Editor _owner;
    private readonly MainViewModel _main;
    private readonly PipeClient _client;

    // Null until the engine first answers.
    private Observation? _observed;

    private Strings Text => _owner.Text;
    private IReadOnlyList<BrokenHandler> Broken => _observed?.Broken ?? [];

    public bool IsKnown => _observed is not null;
    public bool IsPending { get; private set; }
    public bool CanChange => _owner.CanEdit && IsKnown && !IsPending;

    // Another TinyTorrent copy's entry is still TinyTorrent's registration, so
    // it counts as on and the caution flyout names that copy. An entry Windows
    // has disabled does not start anything, so it counts as off.
    public bool Startup => _observed is { Startup: not null, IsStartupDisabled: false };
    public string StartupState => State(Startup);
    public bool StartupUsesOtherCopy => _observed?.Startup is { OtherCopy: not null };
    public string StartupCaution => Other(_observed?.Startup, "startup_other");

    // On only while Windows opens both kinds with TinyTorrent, so turning it
    // on is the one step that makes TinyTorrent open them.
    public bool Handlers =>
        _observed is { Handlers: not null, OpensTorrents: true, OpensMagnets: true };
    public string HandlersState => State(Handlers);
    private bool HandlersUseOtherCopy => _observed?.Handlers is { OtherCopy: not null };

    // A default that starts a missing program needs action before another
    // TinyTorrent copy does, so its message takes the caution flyout.
    public string HandlersCaution =>
        HasBroken
            ? Text.Format(
                "settings",
                "handlers_broken",
                string.Join(
                    ", ",
                    Broken
                        .Select(handler => handler.Program)
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                )
            )
            : Other(_observed?.Handlers, "handlers_other");
    private bool HasBroken => Broken.Count > 0;

    // Repair then asks Windows for an administrator, which Windows marks with
    // a shield on the control that asks.
    private bool Elevates => Broken.Any(handler => handler.IsMachine);

    // The switch covers every other step, so the action appears only for the
    // two it cannot take: removing a missing program's handlers, which can
    // need an administrator, and moving another copy's entries to this one.
    public bool NeedsDefaults => HasBroken || HandlersUseOtherCopy;
    public string DefaultsAction =>
        Text.Get("settings", HasBroken ? "repair_defaults_tip" : "handlers_use_hint");

    public Act DefaultsAct =>
        !HasBroken ? Act.Switch
        : Elevates ? Act.Repair with { Glyph = Segoe.Shield }
        : Act.Repair;

    // The apps Windows opens each kind with, so the person sees what a click
    // on a torrent file or magnet link starts.
    public string TorrentApp =>
        _observed is { } observed ? App(observed.TorrentApp) : Strings.NoValue;
    public string MagnetApp =>
        _observed is { } observed ? App(observed.MagnetApp) : Strings.NoValue;

    public ICommand FixHandlers { get; }
    public ICommand UseStartup { get; }

    public event PropertyChangedEventHandler? PropertyChanged;

    internal Registration(Editor owner, MainViewModel main, PipeClient client)
    {
        _owner = owner;
        _main = main;
        _client = client;
        FixHandlers = new RelayCommand(Fix, () => CanChange);
        UseStartup = new RelayCommand(() => SetStartup(true), () => CanChange);
    }

    public Task Observe() => Register("observe");

    public Task SetStartup(bool enabled) =>
        Register(enabled ? "enable_startup" : "disable_startup");

    public Task SetHandlers(bool enabled) =>
        Register(enabled ? "register_handlers" : "unregister_handlers");

    // The engine removes the person's broken handlers itself. All-users ones
    // need an administrator, so the engine runs once more with Windows'
    // administrator prompt; declining it leaves them as they are. Only the
    // button, which shows the shield, asks for an administrator; the switch
    // never does.
    private async Task Fix()
    {
        if (!await Register("register_handlers"))
            return;
        var classes = Broken
            .Where(handler => handler.IsMachine)
            .Select(handler => handler.Class)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (classes.Count == 0)
            return;
        Begin();
        try
        {
            await EngineProcess.RepairMachine(classes);
        }
        catch (Exception error)
        {
            Report(error);
        }
        finally
        {
            End();
        }
        await Observe();
    }

    private async Task<bool> Register(string action)
    {
        // CanChange also needs a known state, which only this read can give.
        if (!_owner.CanEdit || IsPending)
            return false;
        Begin();
        try
        {
            _observed = await Send(
                action,
                action == "observe" ? Requester.Window : Requester.Person
            );
            return true;
        }
        catch (Exception error)
        {
            Report(error);
            if (error is CommandException && action != "observe")
                try
                {
                    _observed = await Send("observe", Requester.Window);
                }
                catch (Exception) { }
            return false;
        }
        finally
        {
            End();
        }
    }

    private async Task<Observation> Send(string action, Requester requester) =>
        new(await _client.Send("registration", new { action }, requester));

    private void Report(Exception error) =>
        _main.Notifications.Report(error, "failed_registration", null, null);

    private void Begin()
    {
        IsPending = true;
        // Every property would also refresh the switches, which would show the
        // state before this change until the engine answers.
        Changed(nameof(CanChange));
        _owner.Changed(nameof(Editor.IsPending));
    }

    private void End()
    {
        IsPending = false;
        Refresh();
        _owner.Changed(nameof(Editor.IsPending));
    }

    internal void Refresh() => Changed(string.Empty);

    private void Changed(string name)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        foreach (RelayCommand command in new[] { FixHandlers, UseStartup })
            command.Refresh();
    }

    private string State(bool isOn) =>
        !IsKnown ? Strings.NoValue
        : isOn ? _owner.OnText
        : _owner.OffText;

    private string App(string? name) =>
        string.IsNullOrEmpty(name) ? Text.Get("settings", "no_app") : name;

    private string Other(Entry? entry, string key) =>
        entry is { OtherCopy: { } program } ? Text.Format("settings", key, program) : string.Empty;

    // One of TinyTorrent's own registrations. OtherCopy is the program of the
    // other TinyTorrent copy that it starts, or null when it starts this copy.
    private sealed record Entry(string? OtherCopy);

    // A torrent or magnet handler, of any app, that starts a missing program.
    // IsMachine says that it is registered for all users, so removing it needs
    // an administrator.
    private sealed record BrokenHandler(string Program, string Class, bool IsMachine);

    // The engine's answer. An engine from another build can omit a field, which
    // then reads as not registered instead of failing.
    private sealed class Observation(JsonElement reply)
    {
        // Null when TinyTorrent is not registered.
        internal Entry? Handlers { get; } = ReadEntry(reply, "handlers");
        internal Entry? Startup { get; } = ReadEntry(reply, "startup");
        internal bool IsStartupDisabled { get; } =
            Is(reply, "startup_disabled", JsonValueKind.True);

        // A default Windows does not report counts as TinyTorrent's.
        internal bool OpensTorrents { get; } = !Is(reply, "torrent_default", JsonValueKind.False);
        internal bool OpensMagnets { get; } = !Is(reply, "magnet_default", JsonValueKind.False);
        internal string? TorrentApp { get; } = Read(reply, "torrent_app");
        internal string? MagnetApp { get; } = Read(reply, "magnet_app");
        internal IReadOnlyList<BrokenHandler> Broken { get; } =
            reply.TryGetProperty("broken", out var broken)
            && broken.ValueKind == JsonValueKind.Array
                ?
                (BrokenHandler[])[
                    .. broken
                        .EnumerateArray()
                        .Select(handler => new BrokenHandler(
                            Read(handler, "program") ?? string.Empty,
                            Read(handler, "class") ?? string.Empty,
                            Is(handler, "machine", JsonValueKind.True)
                        )),
                ]
                : [];

        // The engine names who holds an entry: "this" copy, an "other" copy,
        // whose program it adds, or "none".
        private static Entry? ReadEntry(JsonElement reply, string name) =>
            Read(reply, name) switch
            {
                null or "none" => null,
                "other" => new(Read(reply, name + "_target") ?? string.Empty),
                _ => new(OtherCopy: null),
            };

        private static string? Read(JsonElement parent, string name) =>
            parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : null;

        private static bool Is(JsonElement parent, string name, JsonValueKind kind) =>
            parent.TryGetProperty(name, out var value) && value.ValueKind == kind;
    }
}
