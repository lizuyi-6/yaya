using DentalStability.Protocol;

namespace DentalStability.Device;

/// <summary>
/// Protocol-aware device client (PRD §09): owns the FrameCodec and the unified state
/// machine, and exposes typed messages upward. It never talks to a concrete BLE API —
/// it only knows <see cref="IDeviceTransport"/>.
/// </summary>
public sealed class DeviceClient : IAsyncDisposable
{
    private readonly IDeviceTransport _transport;
    private readonly FrameCodec _codec = new();
    private readonly object _gate = new();
    private readonly Dictionary<MessageType, TaskCompletionSource<DeviceMessage>> _pendingRequests = new();
    private ushort _nextSequence = 1;
    private CancellationTokenSource? _lifetime;
    private Task? _reconnectTask;
    private bool _userDisconnect;
    private bool _disposed;

    public DeviceClient(IDeviceTransport transport, DeviceClientOptions? options = null)
    {
        _transport = transport ?? throw new ArgumentNullException(nameof(transport));
        Options = options ?? new DeviceClientOptions();
        State = DeviceClientState.Disconnected;
    }

    public DeviceClientOptions Options { get; }

    public DeviceClientState State { get; private set; }

    public IDeviceTransport Transport => _transport;

    /// <summary>Device name reported in HELLO_RSP.</summary>
    public string? DeviceName { get; private set; }

    /// <summary>Device UID learned from DEVICE_INFO (null until received).</summary>
    public string? DeviceUid { get; private set; }

    public event EventHandler<DeviceClientStateChangedEventArgs>? StateChanged;
    public event EventHandler<DeviceMessageReceivedEventArgs>? MessageReceived;
    public event EventHandler<DeviceDecodeIssueEventArgs>? DecodeIssue;
    public event EventHandler? Reconnected;

    // ---------------------------------------------------------------- lifecycle

    public async Task ConnectAsync(CancellationToken ct = default)
    {
        ThrowIfDisposed();
        if (State is DeviceClientState.Connecting or DeviceClientState.Handshaking)
            return;

        _userDisconnect = false;
        _lifetime?.Cancel();
        _lifetime?.Dispose();
        _lifetime = new CancellationTokenSource();

        SetState(DeviceClientState.Connecting);
        try
        {
            await _transport.ConnectAsync(ct);
        }
        catch (Exception e)
        {
            SetState(DeviceClientState.Error, e.Message);
            throw;
        }

        _transport.DataReceived += OnDataReceived;
        _transport.ConnectionLost += OnConnectionLost;

        SetState(DeviceClientState.Handshaking);
        try
        {
            await HandshakeAsync(ct);
        }
        catch (Exception e)
        {
            SetState(DeviceClientState.Error, e.Message);
            await TryDisconnectTransportAsync();
            throw;
        }

        SetState(DeviceClientState.Ready);
    }

    private async Task HandshakeAsync(CancellationToken ct)
    {
        var reply = await RequestAsync<HelloRspPayload>(
            MessageType.HelloReq,
            new HelloReqPayload(ProtocolConstants.CurrentProtocolVersion,
                (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds(), Options.ClientName),
            MessageType.HelloRsp,
            Options.HandshakeTimeout,
            ct);
        if (reply.DeviceProtocolVersion != ProtocolConstants.CurrentProtocolVersion)
            throw new ProtocolException(
                $"Device protocol version {reply.DeviceProtocolVersion} is not supported (PC uses {ProtocolConstants.CurrentProtocolVersion}).");
        DeviceName = reply.DeviceName;
    }

    public async Task DisconnectAsync()
    {
        _userDisconnect = true;
        _lifetime?.Cancel();
        await TryDisconnectTransportAsync();
        SetState(DeviceClientState.Disconnected);
    }

    private async Task TryDisconnectTransportAsync()
    {
        _transport.DataReceived -= OnDataReceived;
        _transport.ConnectionLost -= OnConnectionLost;
        try
        {
            await _transport.DisconnectAsync();
        }
        catch
        {
            // A failing disconnect must not take the client down.
        }
    }

    // ---------------------------------------------------------------- sending

    public Task SendAsync(MessageType type, object? payload, FrameFlags flags = FrameFlags.None, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        if (!_transport.IsConnected)
            throw new TransportDisconnectedException($"Cannot send {type}: transport '{_transport.TransportName}' is not connected.");

        ushort seq;
        lock (_gate) { seq = _nextSequence++; }
        var frame = new Frame(ProtocolConstants.CurrentProtocolVersion, type, flags, seq,
            payload is null ? ReadOnlyMemory<byte>.Empty : PayloadCodec.Encode(type, payload));
        return _transport.SendAsync(FrameCodec.Encode(frame), ct);
    }

    /// <summary>Send a request and await the first response frame of the given type.</summary>
    public async Task<TResponse> RequestAsync<TResponse>(
        MessageType requestType,
        object requestPayload,
        MessageType responseType,
        TimeSpan? timeout = null,
        CancellationToken ct = default)
        where TResponse : class
    {
        var tcs = new TaskCompletionSource<DeviceMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            if (_pendingRequests.ContainsKey(responseType))
                throw new InvalidOperationException($"A request for {responseType} is already pending.");
            _pendingRequests[responseType] = tcs;
        }

        try
        {
            await SendAsync(requestType, requestPayload, FrameFlags.Request, ct);
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(timeout ?? Options.RequestTimeout);
            using var reg = cts.Token.Register(() => tcs.TrySetCanceled(cts.Token));
            var reply = await tcs.Task.ConfigureAwait(false);
            return (TResponse)(reply.Payload
                ?? throw new ProtocolException($"Received {reply.Type} without payload."));
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TimeoutException($"No {responseType} response within timeout.");
        }
        finally
        {
            lock (_gate) { _pendingRequests.Remove(responseType); }
        }
    }

    // ---------------------------------------------------------------- receive

    private void OnDataReceived(object? sender, TransportDataEventArgs e)
    {
        DecodeResult result;
        try
        {
            result = _codec.Feed(e.Data);
        }
        catch (Exception ex)
        {
            // The codec must never take the client down.
            RaiseDecodeIssue(new Protocol.DecodeIssue(Protocol.DecodeIssueKind.GarbageBeforeSof, 0,
                $"Codec failure: {ex.Message}"));
            return;
        }

        foreach (var issue in result.Issues)
            RaiseDecodeIssue(issue);

        foreach (var decoded in result.Frames)
            DispatchFrame(decoded.Frame);
    }

    private void DispatchFrame(Frame frame)
    {
        object? payload = null;
        try
        {
            payload = PayloadCodec.Decode(frame.Type, frame.Payload.Span);
        }
        catch (PayloadCodecException ex)
        {
            RaiseDecodeIssue(new Protocol.DecodeIssue(Protocol.DecodeIssueKind.GarbageBeforeSof, 0,
                $"Payload decode failed for {frame.Type}: {ex.Message}"));
            return; // malformed payload: surface as issue, do not crash
        }

        var message = new DeviceMessage(frame.Type, frame.Flags, frame.Sequence, payload, DateTime.UtcNow);
        if (payload is DeviceInfoPayload info)
            DeviceUid = info.DeviceUid;
        ApplyStateTransitions(message);

        lock (_gate)
        {
            if (_pendingRequests.TryGetValue(message.Type, out var tcs))
                tcs.TrySetResult(message);
        }

        MessageReceived?.Invoke(this, new DeviceMessageReceivedEventArgs(message));
    }

    private void ApplyStateTransitions(DeviceMessage message)
    {
        switch (message.Payload)
        {
            case MeasureEventPayload { EventType: MeasureEventType.Started }:
                if (State == DeviceClientState.Ready) SetState(DeviceClientState.Measuring);
                break;
            case MeasureEventPayload { EventType: MeasureEventType.Completed }
                or MeasureEventPayload { EventType: MeasureEventType.Failed }
                or MeasureEventPayload { EventType: MeasureEventType.Aborted }:
                if (State == DeviceClientState.Measuring) SetState(DeviceClientState.Ready);
                break;
        }
    }

    // ---------------------------------------------------------------- reconnection

    private void OnConnectionLost(object? sender, EventArgs e)
    {
        if (_userDisconnect || _disposed) return;

        _transport.DataReceived -= OnDataReceived;
        _transport.ConnectionLost -= OnConnectionLost;

        if (!Options.AutoReconnect)
        {
            SetState(DeviceClientState.Error, "Transport connection lost.");
            return;
        }

        if (_reconnectTask is { IsCompleted: false }) return;
        _reconnectTask = ReconnectLoopAsync(_lifetime!.Token);
    }

    private async Task ReconnectLoopAsync(CancellationToken ct)
    {
        int attempt = 0;
        while (!ct.IsCancellationRequested && !_userDisconnect && !_disposed)
        {
            attempt++;
            SetState(DeviceClientState.Reconnecting, $"attempt {attempt}");
            try
            {
                await _transport.ConnectAsync(ct);
                _transport.DataReceived += OnDataReceived;
                _transport.ConnectionLost += OnConnectionLost;
                SetState(DeviceClientState.Handshaking);
                await HandshakeAsync(ct);
                SetState(DeviceClientState.Ready);
                Reconnected?.Invoke(this, EventArgs.Empty);
                return;
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch
            {
                await TryDisconnectTransportAsync();
                if (attempt >= Options.MaxReconnectAttempts)
                {
                    SetState(DeviceClientState.Error, $"Reconnection failed after {attempt} attempts.");
                    return;
                }
                var delay = TimeSpan.FromMilliseconds(Math.Min(400 * Math.Pow(2, Math.Min(attempt, 5)), 8000));
                try { await Task.Delay(delay, ct); }
                catch (OperationCanceledException) { return; }
            }
        }
    }

    // ---------------------------------------------------------------- misc

    private void SetState(DeviceClientState next, string? detail = null)
    {
        var previous = State;
        if (previous == next) return;
        State = next;
        StateChanged?.Invoke(this, new DeviceClientStateChangedEventArgs(previous, next, detail));
    }

    private void RaiseDecodeIssue(Protocol.DecodeIssue issue) =>
        DecodeIssue?.Invoke(this, new DeviceDecodeIssueEventArgs(issue));

    private void ThrowIfDisposed()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(DeviceClient));
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        _userDisconnect = true;
        _lifetime?.Cancel();
        await TryDisconnectTransportAsync();
        _transport.Dispose();
        _lifetime?.Dispose();
    }
}
