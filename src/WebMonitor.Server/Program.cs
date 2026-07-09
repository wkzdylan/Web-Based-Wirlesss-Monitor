using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Windows.Forms;
using WebMonitor.Capture;
using WebMonitor.Core;
using WebMonitor.Input;
using WebMonitor.Server;

var builder = WebApplication.CreateBuilder(args);

var configPath = Args.GetValue(args, "--config");
var store = new ConfigStore(configPath);
var config = store.LoadOrCreateDefault();

builder.Services.AddSingleton(store);
builder.Services.AddSingleton<AppConfigProvider>();
builder.Services.AddSingleton<LatestFrameHub>();
builder.Services.AddSingleton<MouseInjector>();
builder.Services.AddSingleton<KeyboardInjector>();
builder.Services.AddHostedService<CaptureEncodeHostedService>();
builder.Services.AddHostedService<MdnsHostedService>();

var app = builder.Build();

app.Urls.Clear();
app.Urls.Add($"http://0.0.0.0:{config.Port}");

app.UseWebSockets(new WebSocketOptions
{
    KeepAliveInterval = TimeSpan.FromSeconds(20)
});

app.UseDefaultFiles();
app.UseStaticFiles();

app.MapGet("/api/info", (AppConfigProvider cfgp) =>
{
    var cfg = cfgp.Current;
    var ipv4 = NetworkInfo.GetLocalIPv4().Select(ip => ip.ToString()).ToArray();
    return Results.Json(new
    {
        port = cfg.Port,
        mdnsName = cfg.MdnsInstanceName,
        useClientNativeResolution = cfg.UseClientNativeResolution,
        targetWidth = cfg.TargetWidth,
        targetHeight = cfg.TargetHeight,
        supportsRelativeInput = true,
        supportsMouseCommands = true,
        supportsTextInput = true,
        ipv4
    }, options: ConfigStore.JsonOptions());
});

app.MapGet("/api/screens", (AppConfigProvider cfgp) =>
{
    var cfg = cfgp.Current;
    var screens = Screen.AllScreens;
    var result = screens.Select((s, i) => new
    {
        index = i,
        deviceName = s.DeviceName,
        primary = s.Primary,
        bounds = new { left = s.Bounds.Left, top = s.Bounds.Top, width = s.Bounds.Width, height = s.Bounds.Height },
        workingArea = new { left = s.WorkingArea.Left, top = s.WorkingArea.Top, width = s.WorkingArea.Width, height = s.WorkingArea.Height }
    }).ToArray();

    return Results.Json(new
    {
        currentMonitorIndex = cfg.MonitorIndex,
        screens = result
    }, options: ConfigStore.JsonOptions());
});

app.MapPost("/api/target", async (HttpContext ctx, AppConfigProvider cfgp) =>
{
    var remote = ctx.Connection.RemoteIpAddress;
    if (remote is not null && !(IPAddress.IsLoopback(remote) || IsPrivateIPv4(remote)))
        return Results.StatusCode(403);

    if (!cfgp.Current.UseClientNativeResolution)
        return Results.Json(new { ignored = true, reason = "client-native-resolution-disabled" }, statusCode: 409, options: ConfigStore.JsonOptions());

    var req = await JsonSerializer.DeserializeAsync<TargetRequest>(ctx.Request.Body, ConfigStore.JsonOptions(), ctx.RequestAborted);
    if (req is null)
        return Results.BadRequest();

    var w = req.Width <= 0 ? (int?)null : Math.Clamp(req.Width, 320, 8192);
    var h = req.Height <= 0 ? (int?)null : Math.Clamp(req.Height, 240, 8192);

    cfgp.SetRuntimeTargetSize(w, h);
    return Results.Json(new { ok = true, width = w, height = h }, options: ConfigStore.JsonOptions());
});

app.MapPost("/api/shutdown", (HttpContext ctx, IHostApplicationLifetime lifetime) =>
{
    var remote = ctx.Connection.RemoteIpAddress;
    if (remote is not null && !IPAddress.IsLoopback(remote))
        return Results.StatusCode(403);

    lifetime.StopApplication();
    return Results.Ok();
});

app.MapPost("/api/input/text", async (HttpContext ctx, KeyboardInjector keyboard, AppConfigProvider cfgp) =>
{
    var remote = ctx.Connection.RemoteIpAddress;
    if (remote is not null && !(IPAddress.IsLoopback(remote) || IsPrivateIPv4(remote)))
        return Results.StatusCode(403);
    if (!cfgp.Current.EnableInput)
        return Results.NotFound();

    var req = await JsonSerializer.DeserializeAsync<TextInputRequest>(ctx.Request.Body, ConfigStore.JsonOptions(), ctx.RequestAborted);
    if (req is null || string.IsNullOrEmpty(req.Text))
        return Results.BadRequest();

    keyboard.SendText(req.Text);
    return Results.Ok();
});

app.MapPost("/api/input/text-plain", async (HttpContext ctx, KeyboardInjector keyboard, AppConfigProvider cfgp) =>
{
    var remote = ctx.Connection.RemoteIpAddress;
    if (remote is not null && !(IPAddress.IsLoopback(remote) || IsPrivateIPv4(remote)))
        return Results.StatusCode(403);
    if (!cfgp.Current.EnableInput)
        return Results.NotFound();

    using var reader = new StreamReader(ctx.Request.Body, Encoding.UTF8);
    var text = await reader.ReadToEndAsync(ctx.RequestAborted);
    if (string.IsNullOrEmpty(text))
        return Results.BadRequest();

    keyboard.SendText(text);
    return Results.Ok();
});

app.MapPost("/api/input/key", async (HttpContext ctx, KeyboardInjector keyboard, AppConfigProvider cfgp) =>
{
    var remote = ctx.Connection.RemoteIpAddress;
    if (remote is not null && !(IPAddress.IsLoopback(remote) || IsPrivateIPv4(remote)))
        return Results.StatusCode(403);
    if (!cfgp.Current.EnableInput)
        return Results.NotFound();

    var req = await JsonSerializer.DeserializeAsync<KeyInputRequest>(ctx.Request.Body, ConfigStore.JsonOptions(), ctx.RequestAborted);
    if (req is null || string.IsNullOrWhiteSpace(req.Key))
        return Results.BadRequest();

    switch (req.Key.Trim().ToLowerInvariant())
    {
        case "backspace":
            keyboard.Backspace();
            break;
        case "enter":
            keyboard.Enter();
            break;
        default:
            return Results.BadRequest();
    }

    return Results.Ok();
});

app.MapPost("/api/input/rightclick", (HttpContext ctx, MouseInjector mouse, AppConfigProvider cfgp) =>
{
    var remote = ctx.Connection.RemoteIpAddress;
    if (remote is not null && !(IPAddress.IsLoopback(remote) || IsPrivateIPv4(remote)))
        return Results.StatusCode(403);
    if (!cfgp.Current.EnableInput)
        return Results.NotFound();

    mouse.RightClick();
    return Results.Ok();
});

app.MapGet("/mjpeg", async (HttpContext ctx, LatestFrameHub hub, AppConfigProvider cfgp, CancellationToken ct) =>
{
    var cfg = cfgp.Current;
    if (!cfg.EnableMjpegs)
        return Results.NotFound();

    ctx.Response.Headers.CacheControl = "no-store, no-cache";
    ctx.Response.ContentType = "multipart/x-mixed-replace; boundary=frame";

    var reader = hub.Subscribe();
    try
    {
        var last = hub.GetLatest();
        if (last is not null)
            await Mjpeg.WriteFrameAsync(ctx, last.Value, ct);

        while (await reader.WaitToReadAsync(ct))
        {
            while (reader.TryRead(out _))
            {
                var frame = hub.GetLatest();
                if (frame is null)
                    continue;
                await Mjpeg.WriteFrameAsync(ctx, frame.Value, ct);
            }
        }
    }
    catch (OperationCanceledException)
    {
    }
    finally
    {
        hub.Unsubscribe(reader);
    }

    return Results.Empty;
});

app.Map("/ws/frames", async (HttpContext ctx, LatestFrameHub hub, AppConfigProvider cfgp) =>
{
    var cfg = cfgp.Current;
    if (!cfg.EnableWebSocketFrames || !ctx.WebSockets.IsWebSocketRequest)
    {
        ctx.Response.StatusCode = 404;
        return;
    }

    using var ws = await ctx.WebSockets.AcceptWebSocketAsync();
    var meta = JsonSerializer.Serialize(new
    {
        protocol = "jpeg+bin",
        monitorIndex = cfg.MonitorIndex
    }, ConfigStore.JsonOptions());
    await ws.SendAsync(Encoding.UTF8.GetBytes(meta), WebSocketMessageType.Text, true, ctx.RequestAborted);

    var reader = hub.Subscribe();
    try
    {
        var lastSeq = 0L;
        while (ws.State == WebSocketState.Open && await reader.WaitToReadAsync(ctx.RequestAborted))
        {
            while (reader.TryRead(out var seq))
            {
                if (seq <= lastSeq)
                    continue;
                lastSeq = seq;

                var frame = hub.GetLatest();
                if (frame is null)
                    continue;

                var payload = BinaryProtocol.Pack(frame.Value);
                await ws.SendAsync(payload, WebSocketMessageType.Binary, true, ctx.RequestAborted);
            }
        }
    }
    catch (OperationCanceledException)
    {
    }
    finally
    {
        hub.Unsubscribe(reader);
    }
});

app.Map("/ws/frames/raw", async (HttpContext ctx, LatestFrameHub hub, AppConfigProvider cfgp) =>
{
    var cfg = cfgp.Current;
    if (!cfg.EnableWebSocketFrames || !ctx.WebSockets.IsWebSocketRequest)
    {
        ctx.Response.StatusCode = 404;
        return;
    }

    using var ws = await ctx.WebSockets.AcceptWebSocketAsync();

    var reader = hub.Subscribe();
    try
    {
        var lastSeq = 0L;
        while (ws.State == WebSocketState.Open && await reader.WaitToReadAsync(ctx.RequestAborted))
        {
            while (reader.TryRead(out var seq))
            {
                if (seq <= lastSeq)
                    continue;
                lastSeq = seq;

                var frame = hub.GetLatest();
                if (frame is null)
                    continue;

                await ws.SendAsync(frame.Value.Jpeg, WebSocketMessageType.Binary, true, ctx.RequestAborted);
            }
        }
    }
    catch (OperationCanceledException)
    {
    }
    finally
    {
        hub.Unsubscribe(reader);
    }
});

app.Map("/ws/input", async (HttpContext ctx, MouseInjector mouse, AppConfigProvider cfgp) =>
{
    var cfg = cfgp.Current;
    if (!cfg.EnableInput || !ctx.WebSockets.IsWebSocketRequest)
    {
        ctx.Response.StatusCode = 404;
        return;
    }

    using var ws = await ctx.WebSockets.AcceptWebSocketAsync();
    var buffer = new byte[16 * 1024];

    while (ws.State == WebSocketState.Open && !ctx.RequestAborted.IsCancellationRequested)
    {
        var result = await ws.ReceiveAsync(buffer, ctx.RequestAborted);
        if (result.MessageType == WebSocketMessageType.Close)
            break;
        if (result.MessageType != WebSocketMessageType.Text)
            continue;

        var text = Encoding.UTF8.GetString(buffer, 0, result.Count);
        var evt = JsonSerializer.Deserialize<PointerEvent>(text, ConfigStore.JsonOptions());
        if (evt is null)
            continue;

        var screens = Screen.AllScreens;
        if (screens.Length == 0)
            continue;
        var screen = (cfg.MonitorIndex >= 0 && cfg.MonitorIndex < screens.Length) ? screens[cfg.MonitorIndex] : screens[0];
        var b = screen.Bounds;

        var x = b.Left + (int)Math.Round(evt.X * (b.Width - 1));
        var y = b.Top + (int)Math.Round(evt.Y * (b.Height - 1));

        mouse.MoveAbsolute(x, y);
        if (evt.Type == "down")
            mouse.LeftDown();
        else if (evt.Type == "up")
            mouse.LeftUp();
    }
});

app.Map("/ws/input/raw", async (HttpContext ctx, MouseInjector mouse, AppConfigProvider cfgp) =>
{
    var cfg = cfgp.Current;
    if (!cfg.EnableInput || !ctx.WebSockets.IsWebSocketRequest)
    {
        ctx.Response.StatusCode = 404;
        return;
    }

    using var ws = await ctx.WebSockets.AcceptWebSocketAsync();
    var buffer = new byte[64];

    while (ws.State == WebSocketState.Open && !ctx.RequestAborted.IsCancellationRequested)
    {
        var result = await ws.ReceiveAsync(buffer, ctx.RequestAborted);
        if (result.MessageType == WebSocketMessageType.Close)
            break;
        if (result.MessageType != WebSocketMessageType.Binary)
            continue;
        if (result.Count < 6)
            continue;

        var type = buffer[0];
        var xU16 = (ushort)(buffer[1] | (buffer[2] << 8));
        var yU16 = (ushort)(buffer[3] | (buffer[4] << 8));
        var x = xU16 / 65535.0;
        var y = yU16 / 65535.0;
        var dx = (short)(buffer[1] | (buffer[2] << 8));
        var dy = (short)(buffer[3] | (buffer[4] << 8));

        var screens = Screen.AllScreens;
        if (screens.Length == 0)
            continue;
        var screen = (cfg.MonitorIndex >= 0 && cfg.MonitorIndex < screens.Length) ? screens[cfg.MonitorIndex] : screens[0];
        var b = screen.Bounds;

        var sx = b.Left + (int)Math.Round(x * (b.Width - 1));
        var sy = b.Top + (int)Math.Round(y * (b.Height - 1));

        if (type == 0)
        {
            mouse.MoveAbsolute(sx, sy);
        }
        else if (type == 1)
        {
            mouse.MoveAndLeftDown(sx, sy);
        }
        else if (type == 2)
        {
            mouse.MoveAndLeftUp(sx, sy);
        }
        else if (type == 3)
        {
            mouse.MoveRelative(dx, dy);
        }
        else if (type == 4)
        {
            mouse.LeftClick();
        }
        else if (type == 5)
        {
            mouse.LeftDown();
        }
        else if (type == 6)
        {
            mouse.LeftUp();
        }
        else if (type == 7)
        {
            mouse.RightClick();
        }
    }
});

app.Run();

static bool IsPrivateIPv4(IPAddress ip)
{
    if (ip.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork)
        return false;
    var b = ip.GetAddressBytes();
    if (b[0] == 10) return true;
    if (b[0] == 172 && b[1] >= 16 && b[1] <= 31) return true;
    if (b[0] == 192 && b[1] == 168) return true;
    return false;
}

sealed record TargetRequest(int Width, int Height);
sealed record TextInputRequest(string Text);
sealed record KeyInputRequest(string Key);
