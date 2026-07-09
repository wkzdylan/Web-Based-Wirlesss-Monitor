using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Avalonia.Media.Imaging;

namespace WebMonitor.DesktopClient;

internal sealed class WebMonitorClient : IAsyncDisposable
{
    private readonly HttpClient _http = new();
    private readonly object _frameGate = new();
    private readonly SemaphoreSlim _frameSignal = new(0);
    private readonly SemaphoreSlim _inputSendLock = new(1, 1);
    private ClientWebSocket? _frameSocket;
    private ClientWebSocket? _inputSocket;
    private CancellationTokenSource? _cts;
    private Task? _frameReceiveTask;
    private Task? _frameDecodeTask;
    private byte[]? _latestFrameBytes;
    private long _latestFrameVersion;
    private long _decodedFrameVersion;

    public string? ConnectedHost { get; private set; }
    public bool IsConnected { get; private set; }
    public bool SupportsRelativeInput { get; private set; }
    public bool SupportsMouseCommands { get; private set; }
    public bool SupportsTextInput { get; private set; }

    public event Action<Bitmap>? FrameReady;
    public event Action<string>? StatusChanged;

    public async Task ConnectAsync(string host, int clientWidth, int clientHeight)
    {
        await DisconnectAsync();

        host = NormalizeHost(host);
        var info = await _http.GetFromJsonAsync<InfoResponse>($"http://{host}/api/info");
        if (info is null)
            throw new InvalidOperationException("Server did not return /api/info.");

        SupportsRelativeInput = info.SupportsRelativeInput;
        SupportsMouseCommands = info.SupportsMouseCommands;
        SupportsTextInput = info.SupportsTextInput;
        ConnectedHost = host;

        _cts = new CancellationTokenSource();
        _frameSocket = new ClientWebSocket();
        _frameSocket.Options.KeepAliveInterval = TimeSpan.FromSeconds(20);
        await _frameSocket.ConnectAsync(new Uri($"ws://{host}/ws/frames/raw"), _cts.Token);

        try
        {
            _inputSocket = new ClientWebSocket();
            _inputSocket.Options.KeepAliveInterval = TimeSpan.FromSeconds(20);
            await _inputSocket.ConnectAsync(new Uri($"ws://{host}/ws/input/raw"), _cts.Token);
        }
        catch
        {
            _inputSocket?.Dispose();
            _inputSocket = null;
        }

        IsConnected = true;
        StatusChanged?.Invoke($"Connected to {host}");

        _frameReceiveTask = Task.Run(() => ReceiveFramesLoopAsync(_cts.Token));
        _frameDecodeTask = Task.Run(() => DecodeFramesLoopAsync(_cts.Token));
        await SendTargetSizeAsync(clientWidth, clientHeight);
    }

    public async Task DisconnectAsync()
    {
        IsConnected = false;
        ConnectedHost = null;
        SupportsRelativeInput = false;
        SupportsMouseCommands = false;
        SupportsTextInput = false;

        if (_cts is not null)
        {
            try
            {
                _cts.Cancel();
            }
            catch
            {
            }
        }

        await CloseSocketAsync(_frameSocket);
        await CloseSocketAsync(_inputSocket);
        _frameSocket?.Dispose();
        _inputSocket?.Dispose();
        _frameSocket = null;
        _inputSocket = null;

        if (_frameReceiveTask is not null)
            await IgnoreFailureAsync(_frameReceiveTask);
        if (_frameDecodeTask is not null)
            await IgnoreFailureAsync(_frameDecodeTask);

        _cts?.Dispose();
        _cts = null;
        _frameReceiveTask = null;
        _frameDecodeTask = null;
        lock (_frameGate)
        {
            _latestFrameBytes = null;
            _latestFrameVersion = 0;
            _decodedFrameVersion = 0;
        }
    }

    public async ValueTask DisposeAsync()
    {
        await DisconnectAsync();
        _http.Dispose();
        _frameSignal.Dispose();
        _inputSendLock.Dispose();
    }

    public async Task SendTargetSizeAsync(int width, int height)
    {
        if (!IsConnected || string.IsNullOrWhiteSpace(ConnectedHost))
            return;

        if (width <= 0 || height <= 0)
            return;

        try
        {
            using var response = await _http.PostAsJsonAsync(
                $"http://{ConnectedHost}/api/target",
                new { width, height });
            response.Dispose();
        }
        catch
        {
        }
    }

    public Task SendAbsoluteMoveAsync(double x, double y, byte type = 0) =>
        SendPacketAsync(BuildAbsolutePacket(type, x, y));

    public Task SendRelativeMoveAsync(double dx, double dy)
    {
        var mx = Math.Clamp((int)Math.Round(dx), short.MinValue, short.MaxValue);
        var my = Math.Clamp((int)Math.Round(dy), short.MinValue, short.MaxValue);
        var packet = new byte[6];
        packet[0] = 3;
        packet[1] = (byte)(mx & 0xff);
        packet[2] = (byte)((mx >> 8) & 0xff);
        packet[3] = (byte)(my & 0xff);
        packet[4] = (byte)((my >> 8) & 0xff);
        return SendPacketAsync(packet);
    }

    public Task SendLeftClickAsync() => SendCommandAsync(4);
    public Task SendLeftDownAsync() => SendCommandAsync(5);
    public Task SendLeftUpAsync() => SendCommandAsync(6);
    public Task SendRightClickAsync() => SendCommandAsync(7);

    public async Task SendTextAsync(string text)
    {
        if (!SupportsTextInput || string.IsNullOrWhiteSpace(ConnectedHost) || string.IsNullOrEmpty(text))
            return;

        try
        {
            using var body = new StringContent(text, Encoding.UTF8, "text/plain");
            using var response = await _http.PostAsync($"http://{ConnectedHost}/api/input/text-plain", body);
            if (!response.IsSuccessStatusCode)
                StatusChanged?.Invoke("Remote text input not supported.");
        }
        catch (Exception ex)
        {
            StatusChanged?.Invoke($"Remote text input failed: {ex.Message}");
        }
    }

    public async Task SendKeyAsync(string key)
    {
        if (!SupportsTextInput || string.IsNullOrWhiteSpace(ConnectedHost))
            return;

        try
        {
            using var body = new StringContent(JsonSerializer.Serialize(new { key }), Encoding.UTF8, "application/json");
            using var response = await _http.PostAsync($"http://{ConnectedHost}/api/input/key", body);
            if (!response.IsSuccessStatusCode)
                StatusChanged?.Invoke("Remote key input not supported.");
        }
        catch (Exception ex)
        {
            StatusChanged?.Invoke($"Remote key input failed: {ex.Message}");
        }
    }

    private async Task ReceiveFramesLoopAsync(CancellationToken ct)
    {
        var socket = _frameSocket;
        if (socket is null)
            return;

        var buffer = new byte[64 * 1024];

        try
        {
            while (!ct.IsCancellationRequested && socket.State == WebSocketState.Open)
            {
                using var frameStream = new MemoryStream();
                WebSocketReceiveResult? result;
                do
                {
                    result = await socket.ReceiveAsync(buffer, ct);
                    if (result.MessageType == WebSocketMessageType.Close)
                        return;
                    if (result.MessageType != WebSocketMessageType.Binary)
                        break;
                    frameStream.Write(buffer, 0, result.Count);
                }
                while (!result.EndOfMessage);

                if (result?.MessageType != WebSocketMessageType.Binary || frameStream.Length == 0)
                    continue;

                lock (_frameGate)
                {
                    _latestFrameBytes = frameStream.ToArray();
                    _latestFrameVersion++;
                }

                if (_frameSignal.CurrentCount == 0)
                    _frameSignal.Release();
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            StatusChanged?.Invoke($"Frame stream stopped: {ex.Message}");
        }
        finally
        {
            IsConnected = false;
        }
    }

    private async Task DecodeFramesLoopAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                await _frameSignal.WaitAsync(ct);

                byte[]? bytes;
                long version;
                lock (_frameGate)
                {
                    bytes = _latestFrameBytes;
                    version = _latestFrameVersion;
                }

                if (bytes is null || version <= _decodedFrameVersion)
                    continue;

                using var stream = new MemoryStream(bytes, writable: false);
                var bitmap = new Bitmap(stream);
                _decodedFrameVersion = version;
                FrameReady?.Invoke(bitmap);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            StatusChanged?.Invoke($"Frame decode stopped: {ex.Message}");
        }
    }

    private Task SendCommandAsync(byte type) =>
        SendPacketAsync(new byte[] { type, 0, 0, 0, 0, 0 });

    private async Task SendPacketAsync(byte[] packet)
    {
        var socket = _inputSocket;
        if (socket is null || socket.State != WebSocketState.Open)
            return;

        await _inputSendLock.WaitAsync();
        try
        {
            await socket.SendAsync(packet, WebSocketMessageType.Binary, true, CancellationToken.None);
        }
        catch (Exception ex)
        {
            StatusChanged?.Invoke($"Input send failed: {ex.Message}");
        }
        finally
        {
            _inputSendLock.Release();
        }
    }

    private static byte[] BuildAbsolutePacket(byte type, double x, double y)
    {
        var px = Math.Clamp((int)Math.Round(Math.Clamp(x, 0d, 1d) * 65535d), 0, 65535);
        var py = Math.Clamp((int)Math.Round(Math.Clamp(y, 0d, 1d) * 65535d), 0, 65535);
        return new byte[]
        {
            type,
            (byte)(px & 0xff),
            (byte)((px >> 8) & 0xff),
            (byte)(py & 0xff),
            (byte)((py >> 8) & 0xff),
            0
        };
    }

    private static async Task CloseSocketAsync(ClientWebSocket? socket)
    {
        if (socket is null)
            return;

        try
        {
            if (socket.State == WebSocketState.Open)
            {
                await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye", CancellationToken.None);
            }
        }
        catch
        {
        }
    }

    private static async Task IgnoreFailureAsync(Task task)
    {
        try
        {
            await task;
        }
        catch
        {
        }
    }

    private static string NormalizeHost(string host)
    {
        host = host.Trim();
        host = host.Replace("http://", "", StringComparison.OrdinalIgnoreCase);
        host = host.Replace("ws://", "", StringComparison.OrdinalIgnoreCase);
        host = host.TrimEnd('/');
        return host;
    }

    private sealed record InfoResponse(
        int Port,
        string MdnsName,
        bool UseClientNativeResolution,
        int? TargetWidth,
        int? TargetHeight,
        bool SupportsRelativeInput,
        bool SupportsMouseCommands,
        bool SupportsTextInput,
        string[] Ipv4);
}
