using System.Buffers;
using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text.Json;

namespace Syno.TinyTorrent.Shared.Engine;

internal sealed partial class PipeClient : IDisposable
{
    private const int MaximumFrame = 16 * 1024 * 1024;

    // Together these fit the engine pipe's 64 outstanding requests per connection.
    private const int CommandLimit = 32;
    private const int ReadLimit = 32;
    internal static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(15);
    private readonly Strings _strings;
    private readonly object _gate = new();
    private readonly CancellationTokenSource _lifetime = new();
    private readonly Queue<Request> _commands = new();

    // At most one unsent read per consumer, oldest first, so consumers take turns.
    private readonly List<Request> _reads = [];
    private readonly SemaphoreSlim _queued = new(0);
    private readonly Dictionary<long, PendingReply> _replies = [];
    private Task? _pump;
    private int _commandCount;
    private long _requestId;
    private bool _connected;
    private int? _processId;
    private bool _disposed;
    private bool _hasConnected;

    // The context of the inspector's subscription, or null once it is released
    // or withdrawn. An observation of another context belongs to a view the
    // inspector has left, so the receive loop drops it and returns its buffer
    // at once. The inspector still checks each observation, because its view
    // can change after the receive thread let one through.
    private long? _observed;
    private string? _dataDirectory;
    internal string? DataDirectory => _dataDirectory;
    internal bool IsConnected
    {
        get
        {
            lock (_gate)
                return _connected;
        }
    }
    internal int? ProcessId
    {
        get
        {
            lock (_gate)
                return _processId;
        }
    }

    internal event Action<JsonElement>? Snapshot;
    internal event Action<Disconnection>? Disconnected;
    internal event Action<string>? Control;

    // The engine names the Settings card to open.
    internal event Action<string>? SettingsRequested;
    internal event Action<string>? TorrentRequested;
    internal event Action<string[], string>? DownloadRequested;
    internal event Action<JsonElement>? Toast;
    // An observation of the inspector's subscription, on the receive thread;
    // the handler takes it over.
    internal event Action<Observation>? Observed;
    internal event Action<CommandReply>? CommandReplied;

    internal PipeClient(Strings strings) => _strings = strings;

    internal void Start()
    {
        lock (_gate)
        {
            if (_disposed || _pump is not null)
                return;
            _pump = Task.Run(Run);
        }
    }

    internal Task<JsonElement> Send(string name, object? arguments, Requester requester) =>
        Enqueue(new Request(name, arguments, requester));

    // Each caller needs its own reply; these reads neither coalesce nor
    // announce a command that would invalidate the Inspector's context.
    internal Task<JsonElement> Read(string name, object? arguments) =>
        Enqueue(new Request(name, arguments, (Requester?)null));

    private Task<JsonElement> Enqueue(Request request)
    {
        lock (_gate)
        {
            if (_disposed || !_connected)
                return Task.FromException<JsonElement>(
                    new IOException(_strings.Get("connection", "unavailable"))
                );
            if (_commandCount >= CommandLimit)
                return Task.FromException<JsonElement>(
                    new IOException(_strings.Get("connection", "overload"))
                );
            _commands.Enqueue(request);
            _commandCount++;
            _queued.Release();
            return request.Completion.Task;
        }
    }

    // A read that only refreshes a view. It waits behind commands, and a newer
    // read from the same consumer replaces it until it is sent; both callers
    // then receive the newer outcome.
    internal Task<JsonElement> Read(Consumer consumer, string name, object? arguments = null)
    {
        lock (_gate)
        {
            if (_disposed || !_connected)
                return Task.FromException<JsonElement>(
                    new IOException(_strings.Get("connection", "unavailable"))
                );
            if (_reads.Find(read => read.Consumer == consumer) is { } pending)
            {
                pending.Replace(name, arguments);
                return pending.Completion.Task;
            }
            var request = new Request(name, arguments, consumer);
            _reads.Add(request);
            _queued.Release();
            return request.Completion.Task;
        }
    }

    // Replaces the inspector's subscription: the engine sends an observation of
    // each torrent at once and pushes fresh ones while the subscription holds.
    // An unsent subscription is replaced by the next, and Withdraw cancels it.
    internal Task<JsonElement> Subscribe(long context, Dictionary<string, object> arguments)
    {
        arguments["context"] = context;
        lock (_gate)
        {
            _observed = context;
        }
        return Read(Consumer.Inspector, "subscribe", arguments);
    }

    // Ends the inspector's subscription, so the engine stops collecting for it.
    internal Task<JsonElement> Release()
    {
        lock (_gate)
        {
            _observed = null;
        }
        return Read(Consumer.Inspector, "subscribe", new { torrent_ids = Array.Empty<string>() });
    }

    // Cancels the consumer's unsent read. A read already sent completes, and
    // its consumer ignores the outcome.
    internal void Withdraw(Consumer consumer)
    {
        lock (_gate)
        {
            if (consumer == Consumer.Inspector)
            {
                _observed = null;
            }
            if (_reads.Find(read => read.Consumer == consumer) is not { } pending)
                return;
            _reads.Remove(pending);
            pending.Completion.TrySetCanceled();
            Debug.WriteLine(
                $"Unsent engine read '{pending.Name}' cancelled ({consumer}): withdrawn."
            );
        }
    }

    private Request? Next(IEnumerable<Consumer?> active)
    {
        lock (_gate)
        {
            if (_commands.TryDequeue(out var command))
                return command;
            if (active.Count(consumer => consumer is not null) >= ReadLimit)
                return null;
            var index = _reads.FindIndex(read =>
                read.Consumer != Consumer.Summary || !active.Contains(Consumer.Summary)
            );
            if (index < 0)
                return null;
            var read = _reads[index];
            _reads.RemoveAt(index);
            return read;
        }
    }

    // How long an engine this window started may take to accept the pipe; until
    // then a timeout is a cold start, not a failure that reveals the window.
    private static readonly TimeSpan StartGrace = TimeSpan.FromSeconds(5);

    private async Task Run()
    {
        long? launchedAt = null;
        Exception? launchFailure = null;
        string? lastFailure = null;
        var token = _lifetime.Token;
        try
        {
            while (!token.IsCancellationRequested)
            {
                using var pipe = CreatePipe();
                try
                {
                    // Without a running engine, waiting for its pipe only
                    // delays the start.
                    if (launchedAt is null && !_hasConnected && !EngineProcess.IsRunning())
                        Launch();
                    // An engine this window started is awaited for the rest of
                    // its grace, so the window connects once the pipe exists.
                    var timeout = 1000;
                    if (launchedAt is { } started && !_hasConnected)
                        timeout = Math.Max(
                            timeout,
                            (int)(
                                StartGrace.TotalMilliseconds - (Environment.TickCount64 - started)
                            )
                        );
                    try
                    {
                        await pipe.ConnectAsync(timeout, token);
                    }
                    catch (TimeoutException) when (launchedAt is null && !_hasConnected)
                    {
                        Launch();
                        throw;
                    }
                    var hello = await ReadGreeting(pipe, _strings, token);
                    var store = hello.TryGetProperty("data_directory", out var directory)
                        ? directory.GetString()
                        : null;
#if DEBUG
                    // Preserve this engine's store before replacing its process.
                    // Another build's engine stops before its version is
                    // checked, because a different version is the usual case.
                    if (!_hasConnected && EngineProcess.StopOther(pipe))
                    {
                        _dataDirectory = store ?? _dataDirectory;
                        continue;
                    }
#endif
                    CheckVersion(pipe, hello);
                    _ =
                        hello.GetProperty("session_id").GetString()
                        ?? throw new InvalidDataException();
                    _dataDirectory = store ?? _dataDirectory;
                    _hasConnected = true;
                    lock (_gate)
                    {
                        token.ThrowIfCancellationRequested();
                        _processId = EngineProcess.ProcessId(pipe);
                        _connected = true;
                    }
                    launchFailure = null;
                    lastFailure = null;
                    await RunConnection(pipe, token);
                }
                catch (Exception error) when (!token.IsCancellationRequested)
                {
                    Disconnect(error);
                    var starting =
                        error is TimeoutException
                        && launchFailure is null
                        && launchedAt is { } launched
                        && Environment.TickCount64 - launched < StartGrace.TotalMilliseconds;
                    if (!starting)
                    {
                        // A timeout adds nothing to the window's own disconnected message.
                        var message =
                            error is TimeoutException
                                ? launchFailure?.Message ?? string.Empty
                                : _strings.Error(error);
                        if (message != lastFailure)
                            Disconnected?.Invoke(new(message, error is VersionException));
                        lastFailure = message;
                    }
                    try
                    {
                        await Task.Delay(1000, token);
                    }
                    catch (OperationCanceledException)
                    {
                        Debug.WriteLine(
                            "Engine reconnect wait cancelled: pipe client is stopping."
                        );
                    }
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    Debug.WriteLine("Engine connection loop cancelled: pipe client is stopping.");
                    break;
                }
                catch (IOException) when (token.IsCancellationRequested)
                {
                    break;
                }
            }
        }
        finally
        {
            _lifetime.Cancel();
            Disconnect();
        }

        void Launch()
        {
            launchedAt = Environment.TickCount64;
            try
            {
                EngineProcess.Launch(_strings, _dataDirectory);
            }
            catch (Exception error)
            {
                launchFailure = error;
                throw;
            }
        }
    }

    private async Task RunConnection(NamedPipeClientStream pipe, CancellationToken token)
    {
        using var connection = CancellationTokenSource.CreateLinkedTokenSource(token);
        var receive = Receive(pipe, connection.Token);
        List<(Request Request, Task Task)> active = [];
        try
        {
            await Execute(
                pipe,
                new Request("snapshot", new { subscribe = true }, Consumer.Summary),
                connection.Token
            );
            var queued = _queued.WaitAsync(connection.Token);
            while (!connection.IsCancellationRequested)
            {
                if (receive.IsCompleted)
                    await receive;
                foreach (var completed in active.Where(item => item.Task.IsCompleted).ToArray())
                {
                    await completed.Task;
                    active.Remove(completed);
                }
                if (queued.IsCompleted)
                {
                    await queued;
                    queued = _queued.WaitAsync(connection.Token);
                }
                var request = Next(active.Select(item => item.Request.Consumer));
                if (request is not null)
                {
                    active.Add((request, Execute(pipe, request, connection.Token)));
                    await request.Written.Task;
                    continue;
                }
                await Task.WhenAny(active.Select(item => item.Task).Append(queued).Append(receive));
            }
        }
        finally
        {
            connection.Cancel();
            pipe.Dispose();
            await Task.WhenAll(active.Select(item => item.Task).Append(receive))
                .ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    private void Disconnect(Exception? error = null)
    {
        lock (_gate)
        {
            _connected = false;
            _processId = null;
            foreach (var request in _commands.Concat(_reads))
            {
                if (error is null)
                {
                    request.Completion.TrySetCanceled(_lifetime.Token);
                    Debug.WriteLine(
                        $"Queued engine request '{request.Name}' cancelled: connection closed."
                    );
                }
                else
                    request.Completion.TrySetException(
                        new IOException(_strings.Get("connection", "unavailable"), error)
                    );
            }
            _commandCount -= _commands.Count;
            _commands.Clear();
            _reads.Clear();
        }
    }

    internal async Task RefreshSnapshot()
    {
        Task read;
        lock (_gate)
        {
            if (_disposed || !_connected)
                return;
            read = Read(Consumer.Summary, "snapshot");
        }
        // The connection loop reports failures from these optional refreshes.
        await read.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }

    private async Task Execute(NamedPipeClientStream pipe, Request request, CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(RequestTimeout);
        var requestId = Interlocked.Increment(ref _requestId);
        try
        {
            var arguments = JsonSerializer.SerializeToElement(request.Arguments);
            var fields = request.Arguments is null
                ? new Dictionary<string, JsonElement>()
                : arguments
                    .EnumerateObject()
                    .ToDictionary(property => property.Name, property => property.Value);
            fields["request_id"] = JsonSerializer.SerializeToElement(requestId);
            fields["command"] = JsonSerializer.SerializeToElement(request.Name);
            var pending = new PendingReply(request, arguments);
            lock (_gate)
                _replies.Add(requestId, pending);
            await Write(pipe, fields, deadline.Token);
            request.Written.TrySetResult();
            var reply = await pending.Completion.Task.WaitAsync(deadline.Token);
            var data = ReadOutcome(reply, request.Name);
            request.Completion.TrySetResult(data);
        }
        catch (CommandException error)
        {
            request.Completion.TrySetException(error);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            Debug.WriteLine($"Engine request '{request.Name}' cancelled: connection closed.");
            request.Completion.TrySetCanceled(token);
        }
        catch (OperationCanceledException error) when (deadline.IsCancellationRequested)
        {
            Debug.WriteLine(
                $"Engine request '{request.Name}' timed out after {RequestTimeout.TotalSeconds} seconds."
            );
            var failure = new TimeoutException(_strings.Get("connection", "uncertain"), error);
            request.Completion.TrySetException(failure);
            throw failure;
        }
        catch (Exception error)
        {
            request.Completion.TrySetException(error);
            throw;
        }
        finally
        {
            request.Written.TrySetResult();
            lock (_gate)
            {
                _replies.Remove(requestId);
                if (request.Consumer is null)
                    _commandCount--;
            }
        }
    }

    private async Task Receive(NamedPipeClientStream pipe, CancellationToken token)
    {
        JsonElement? snapshot = null;
        try
        {
            while (true)
            {
                var (document, bytes) = await ReadPooled(pipe, token);
                var root = document.RootElement;
                if (root.TryGetProperty("type", out var kind) && kind.ValueEquals("observation"))
                {
                    if (Keeps(root))
                        Observed?.Invoke(new(document, bytes));
                    else
                        Return(document, bytes);
                    continue;
                }
                var message = root.Clone();
                Return(document, bytes);
                if (message.TryGetProperty("type", out var type))
                {
                    var notification = type.GetString();
                    if (notification is "activate" or "close" or "confirm_exit" or "activations")
                        Control?.Invoke(notification);
                    else if (notification == "settings")
                        SettingsRequested?.Invoke(message.GetProperty("setting").GetString()!);
                    else if (notification == "torrent")
                        TorrentRequested?.Invoke(message.GetProperty("torrent_id").GetString()!);
                    else if (notification == "redownload")
                        DownloadRequested?.Invoke(
                            message.GetProperty("torrent_ids").EnumerateArray().Select(id => id.GetString()!).ToArray(),
                            message.GetProperty("destination").GetString()!);
                    else if (notification == "toast")
                        Toast?.Invoke(message);
                    else if (notification == "snapshot")
                        Publish(ReadOutcome(message, "snapshot"));
                }
                else if (message.TryGetProperty("request_id", out var id))
                {
                    PendingReply? pending;
                    lock (_gate)
                        _replies.TryGetValue(id.GetInt64(), out pending);
                    if (pending is null)
                        continue;
                    // Publish snapshots in receive order, before later save
                    // continuations can confirm newer settings on the UI thread.
                    if (
                        pending.Request.Name == "snapshot"
                        && message.GetProperty("ok").GetBoolean()
                    )
                        Publish(message.GetProperty("data"));
                    if (pending.Request.Requester is { } requester)
                        CommandReplied?.Invoke(Reply(pending, requester, message));
                    pending.Completion.TrySetResult(message);
                }
            }
        }
        catch (Exception error)
            when (token.IsCancellationRequested
                && error is OperationCanceledException or IOException or ObjectDisposedException
            )
        {
            Debug.WriteLine("Engine message receive cancelled: connection closed.");
            lock (_gate)
                foreach (var pending in _replies.Values)
                    pending.Completion.TrySetCanceled(token);
        }
        catch (Exception error)
        {
            lock (_gate)
                foreach (var pending in _replies.Values)
                    pending.Completion.TrySetException(error);
            throw;
        }

        void Publish(JsonElement data)
        {
            if (
                snapshot is { } latest
                && data.GetProperty("sequence").GetInt64()
                    <= latest.GetProperty("sequence").GetInt64()
            )
                return;
            snapshot = data;
            Snapshot?.Invoke(data);
        }

        CommandReply Reply(PendingReply pending, Requester requester, JsonElement message)
        {
            var succeeded = message.GetProperty("ok").GetBoolean();
            JsonElement? confirmed = null;
            if (
                succeeded
                && message.TryGetProperty("data", out var data)
                && data.ValueKind == JsonValueKind.Object
                && data.TryGetProperty("snapshot_sequence", out var sequence)
                && snapshot is { } latest
                && latest.GetProperty("sequence").GetInt64() >= sequence.GetInt64()
            )
                confirmed = latest;
            return new(
                pending.Request.Name,
                pending.Arguments,
                requester,
                succeeded,
                confirmed
            );
        }
    }

    // Whether an observation is of the inspector's current subscription.
    private bool Keeps(JsonElement observation)
    {
        var context = observation.GetProperty("context").GetInt64();
        lock (_gate)
        {
            return context == _observed;
        }
    }

    internal static NamedPipeClientStream CreatePipe() =>
        new(
            ".",
            "TinyTorrent." + EngineProcess.LogonSid,
            PipeDirection.InOut,
            PipeOptions.Asynchronous,
            TokenImpersonationLevel.Identification
        );

    internal static JsonElement ReadOutcome(JsonElement reply, string command)
    {
        if (!reply.GetProperty("ok").GetBoolean())
        {
            var error = reply.GetProperty("error");
            throw new CommandException(
                error.GetProperty("code").GetString()!,
                error.TryGetProperty("detail", out var detail) ? detail.GetString() : null,
                command
            );
        }
        return reply.TryGetProperty("data", out var value) ? value : default;
    }

    // A time the engine sends in Unix seconds; it sends 0 for a time it does
    // not have.
    internal static DateTimeOffset? ReadTime(JsonElement value)
    {
        var seconds = value.GetInt64();
        return seconds > 0 ? DateTimeOffset.FromUnixTimeSeconds(seconds) : null;
    }

    private static async Task<JsonElement> ReadGreeting(
        Stream pipe,
        Strings strings,
        CancellationToken token
    )
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(RequestTimeout);
        try
        {
            var hello = await Read(pipe, deadline.Token);
            if (hello.GetProperty("type").GetString() != "hello")
                throw new InvalidDataException(strings.Get("connection", "unavailable"));
            return hello;
        }
        catch (OperationCanceledException error) when (!token.IsCancellationRequested)
        {
            Debug.WriteLine("Engine greeting wait timed out.");
            throw new TimeoutException(strings.Get("connection", "unavailable"), error);
        }
    }

    private static void CheckVersion(NamedPipeClientStream pipe, JsonElement hello)
    {
        if (hello.TryGetProperty("version", out var version) && version.GetInt32() == 42)
            return;
        throw new VersionException(EngineProcess.Executable(pipe));
    }

    internal static async Task ForwardOpen(Strings strings)
    {
        try
        {
            using var pipe = CreatePipe();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            await pipe.ConnectAsync(timeout.Token);
            CheckVersion(pipe, await ReadGreeting(pipe, strings, timeout.Token));
            await Write(pipe, new { request_id = 1, command = "open" }, timeout.Token);
            while (true)
            {
                var reply = await Read(pipe, timeout.Token);
                if (!reply.TryGetProperty("request_id", out var id) || id.GetInt64() != 1)
                    continue;
                ReadOutcome(reply, "open");
                return;
            }
        }
        catch (Exception error) when (error is OperationCanceledException or TimeoutException)
        {
            Debug.WriteLine("Forwarding the open request to the engine timed out.");
            throw new IOException(strings.Get("connection", "unavailable"), error);
        }
    }

    // A torrent's folders can lie 100 deep, libtorrent's limit, and its tree
    // then needs about 205 levels. MaximumFrame is what bounds a message.
    private static readonly JsonDocumentOptions MessageOptions = new() { MaxDepth = 256 };

    private static async Task<JsonElement> Read(Stream pipe, CancellationToken token)
    {
        var (document, bytes) = await ReadPooled(pipe, token);
        var message = document.RootElement.Clone();
        Return(document, bytes);
        return message;
    }

    // Reads one message into a pooled buffer and parses it there, also into
    // pooled buffers. The caller gives both back through Return once nothing
    // reads the message; a message never given back is left to the garbage
    // collector.
    private static async Task<(JsonDocument Document, byte[] Bytes)> ReadPooled(
        Stream pipe,
        CancellationToken token
    )
    {
        var header = new byte[4];
        await pipe.ReadExactlyAsync(header, token);
        var length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length <= 0 || length > MaximumFrame)
            throw new InvalidDataException("Invalid pipe frame length.");
        var bytes = ArrayPool<byte>.Shared.Rent(length);
        try
        {
            var message = bytes.AsMemory(0, length);
            await pipe.ReadExactlyAsync(message, token);
            return (JsonDocument.Parse(message, MessageOptions), bytes);
        }
        catch
        {
            ArrayPool<byte>.Shared.Return(bytes);
            throw;
        }
    }

    private static void Return(JsonDocument document, byte[] bytes)
    {
        document.Dispose();
        ArrayPool<byte>.Shared.Return(bytes);
    }

    private static async Task Write(Stream pipe, object message, CancellationToken token)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(message);
        if (bytes.Length > MaximumFrame)
            throw new InvalidDataException("Pipe frame exceeds the limit.");
        var header = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(header, bytes.Length);
        await pipe.WriteAsync(header, token);
        await pipe.WriteAsync(bytes, token);
        await pipe.FlushAsync(token);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
            _connected = false;
            _lifetime.Cancel();
        }
        Disconnect();
        _ = Stop();
    }

    private async Task Stop()
    {
        try
        {
            if (_pump is { } pump)
                await pump.ConfigureAwait(false);
        }
        catch (Exception error)
        {
            Debug.WriteLine($"Pipe client stopped: {error.Message}");
        }
        finally
        {
            _lifetime.Dispose();
        }
    }

    // Why the window has no engine. An engine of another version keeps running,
    // so restarting the window's own engine cannot replace it.
    internal readonly record struct Disconnection(string Reason, bool IsOtherVersion);

    // Snapshot is the received snapshot that already holds a successful
    // command's effect. It is null when that snapshot arrives later, through
    // the Snapshot event, or when the command publishes none.
    internal readonly record struct CommandReply(
        string Command,
        JsonElement Arguments,
        Requester Requester,
        bool Succeeded,
        JsonElement? Snapshot
    );

    /// <summary>
    /// One torrent's section as the inspector's subscription saw it. The
    /// message stays in the pooled buffers it was read and parsed into, so a
    /// large peer list is read in place: never copied and never parsed again.
    /// </summary>
    internal sealed class Observation
    {
        private readonly JsonDocument _document;
        private byte[]? _bytes;

        // Takes over the pooled buffers of an observation message.
        internal Observation(JsonDocument document, byte[] bytes)
        {
            _document = document;
            _bytes = bytes;
            var message = document.RootElement;
            SessionId = message.GetProperty("session_id").GetString()!;
            Context = message.GetProperty("context").GetInt64();
            TorrentId = message.GetProperty("torrent_id").GetString()!;
            try
            {
                Detail = ReadOutcome(message, "torrent");
            }
            catch (CommandException error)
            {
                Failure = error;
            }
        }

        internal string SessionId { get; }
        internal long Context { get; }
        internal string TorrentId { get; }

        /// <summary>
        /// Why the engine could not read the torrent, or null when
        /// <see cref="Detail"/> holds its section.
        /// </summary>
        internal CommandException? Failure { get; }

        /// <summary>
        /// The section's values and <c>ready</c>, readable until
        /// <see cref="Return"/>.
        /// </summary>
        internal JsonElement Detail { get; }

        /// <summary>
        /// Gives the buffers back to the pool. Call it once nothing reads
        /// <see cref="Detail"/>, workers included; an observation never
        /// returned is left to the garbage collector.
        /// </summary>
        internal void Return()
        {
            // A second return would hand one buffer to two readers.
            if (_bytes is not { } bytes)
                return;
            _bytes = null;
            PipeClient.Return(_document, bytes);
        }
    }

    // The engine speaks another protocol version. The path of its executable is
    // read while the pipe is open, because the text says where it runs.
    private sealed class VersionException(string? executable)
        : Exception("The engine speaks another protocol version."), IFailure
    {
        public string Describe(Strings text) => EngineProcess.VersionMessage(executable, text);
    }

    private sealed record PendingReply(Request Request, JsonElement Arguments)
    {
        internal TaskCompletionSource<JsonElement> Completion { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    // Commands name their requester, refreshes name their consumer, and
    // independent reads name neither.
    private sealed class Request
    {
        internal Request(string name, object? arguments, Requester? requester)
        {
            Name = name;
            Arguments = arguments;
            Requester = requester;
        }

        internal Request(string name, object? arguments, Consumer consumer)
        {
            Name = name;
            Arguments = arguments;
            Consumer = consumer;
        }

        internal string Name { get; private set; }
        internal object? Arguments { get; private set; }
        internal Consumer? Consumer { get; }
        internal Requester? Requester { get; }
        internal TaskCompletionSource Written { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource<JsonElement> Completion { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal void Replace(string name, object? arguments)
        {
            Name = name;
            Arguments = arguments;
        }
    }
}

internal sealed class CommandException(string code, string? detail, string? command = null)
    : Exception(detail is null ? code : code + ": " + detail), IFailure
{
    // The engine's word, which also keys its text.
    public string Code { get; } = code;
    public string? Detail { get; } = detail;
    public string? Command { get; } = command;
    internal EngineFailure Reason { get; } = Read(code);

    public string Describe(Strings text) => text.Error(Code, Detail);

    private static EngineFailure Read(string code) =>
        code switch
        {
            "starting" => EngineFailure.Starting,
            "storage_failed" => EngineFailure.Storage,
            "metadata_unavailable" => EngineFailure.MetadataUnavailable,
            "alias_conflict" => EngineFailure.AliasConflict,
            "preview_expired" => EngineFailure.PreviewExpired,
            "invalid_destination" or "move_destination_unavailable" => EngineFailure.Destination,
            "move_failed" or "move_interrupted" => EngineFailure.Move,
            _ => EngineFailure.Other,
        };
}
