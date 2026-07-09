using System.Net;
using System.Net.Sockets;
using WebMonitor.Core;

namespace WebMonitor.Server;

public sealed class MdnsHostedService : IHostedService, IDisposable
{
    private readonly AppConfigProvider _cfgp;
    private CancellationTokenSource? _cts;
    private Task? _run;

    public MdnsHostedService(AppConfigProvider cfgp)
    {
        _cfgp = cfgp;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (!_cfgp.Current.EnableMdns)
            return Task.CompletedTask;

        _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _run = Task.Run(() => RunAsync(_cts.Token), _cts.Token);
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (_cts is null)
            return;

        _cts.Cancel();
        if (_run is not null)
            await Task.WhenAny(_run, Task.Delay(2000, cancellationToken));
    }

    public void Dispose()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;
    }

    private async Task RunAsync(CancellationToken ct)
    {
        var cfg = _cfgp.Current;
        var instanceName = cfg.MdnsInstanceName;
        var safeHost = MakeHostLabel(instanceName);
        var hostName = $"{safeHost}.local";
        var httpService = "_http._tcp.local";
        var wmService = "_web-monitor._tcp.local";
        var httpInstance = $"{instanceName}.{httpService}";
        var wmInstance = $"{instanceName}.{wmService}";

        using var udp = new UdpClient(AddressFamily.InterNetwork);
        udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        udp.Client.Bind(new IPEndPoint(IPAddress.Any, 5353));
        udp.JoinMulticastGroup(IPAddress.Parse("224.0.0.251"));

        var mcastEp = new IPEndPoint(IPAddress.Parse("224.0.0.251"), 5353);

        _ = Task.Run(async () =>
        {
            while (!ct.IsCancellationRequested)
            {
                foreach (var ip in NetworkInfo.GetLocalIPv4())
                {
                    var pkt = MdnsPacket.BuildAnnouncement(
                        hostName,
                        httpService,
                        httpInstance,
                        wmService,
                        wmInstance,
                        (ushort)cfg.Port,
                        ip);
                    await udp.SendAsync(pkt, pkt.Length, mcastEp);
                }
                await Task.Delay(TimeSpan.FromSeconds(30), ct);
            }
        }, ct);

        while (!ct.IsCancellationRequested)
        {
            UdpReceiveResult rx;
            try
            {
                rx = await udp.ReceiveAsync(ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (SocketException)
            {
                continue;
            }

            var query = MdnsPacket.TryParseQuery(rx.Buffer);
            if (query is null)
                continue;

            if (!query.Value.Names.Any(n =>
                    string.Equals(n, httpService, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(n, wmService, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(n, httpInstance, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(n, wmInstance, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(n, hostName, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            foreach (var ip in NetworkInfo.GetLocalIPv4())
            {
                var response = MdnsPacket.BuildResponse(
                    hostName,
                    httpService,
                    httpInstance,
                    wmService,
                    wmInstance,
                    (ushort)cfg.Port,
                    ip);

                await udp.SendAsync(response, response.Length, mcastEp);
            }
        }
    }

    private static string MakeHostLabel(string s)
    {
        var trimmed = s.Trim().ToLowerInvariant();
        if (trimmed.Length == 0)
            return "webmonitor";

        var sb = new System.Text.StringBuilder(trimmed.Length);
        foreach (var ch in trimmed)
        {
            if ((ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9') || ch == '-')
                sb.Append(ch);
            else if (ch == ' ' || ch == '_' || ch == '.')
                sb.Append('-');
        }

        var outStr = sb.ToString().Trim('-');
        if (outStr.Length == 0)
            return "webmonitor";
        if (outStr.Length > 15)
            return outStr[..15];
        return outStr;
    }
}
