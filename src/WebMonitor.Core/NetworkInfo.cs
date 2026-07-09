using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace WebMonitor.Core;

public static class NetworkInfo
{
    public static IReadOnlyList<IPAddress> GetLocalIPv4()
    {
        var list = new List<IPAddress>();

        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up)
                continue;

            if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                continue;

            var ipProps = nic.GetIPProperties();
            foreach (var uni in ipProps.UnicastAddresses)
            {
                if (uni.Address.AddressFamily == AddressFamily.InterNetwork)
                    list.Add(uni.Address);
            }
        }

        return list.Distinct().ToArray();
    }
}

