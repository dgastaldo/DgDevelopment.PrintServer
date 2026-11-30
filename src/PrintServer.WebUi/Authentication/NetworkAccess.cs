using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Microsoft.Extensions.Options;

namespace PrintServer.WebUi.Authentication;

public sealed class NetworkAccess
{
    private static readonly TimeSpan CacheLifetime = TimeSpan.FromSeconds(30);

    private readonly IReadOnlyList<IPNetwork> _configured;
    private readonly Func<IReadOnlyList<IPNetwork>> _local;
    private readonly TimeProvider _time;
    private IReadOnlyList<IPNetwork> _cached = [];
    private DateTimeOffset _cachedAt = DateTimeOffset.MinValue;

    public NetworkAccess(IOptions<WebUiOptions> options, TimeProvider time)
        : this(options, time, LocalNetworks)
    {
    }

    public NetworkAccess(IOptions<WebUiOptions> options, TimeProvider time, Func<IReadOnlyList<IPNetwork>> local)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(local);

        _configured = [.. options.Value.AllowedNetworks.Select(Parse)];
        _local = local;
        _time = time;
    }

    public bool IsAutomatic => _configured.Count == 0;

    public bool IsAllowed(IPAddress? remote)
    {
        if (remote is null)
        {
            return true;
        }

        var address = remote.IsIPv4MappedToIPv6 ? remote.MapToIPv4() : remote;
        if (IPAddress.IsLoopback(address))
        {
            return true;
        }

        var networks = IsAutomatic ? Local() : _configured;
        return networks.Any(network => network.Contains(address));
    }

    public static IPNetwork Parse(string text)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);

        if (IPNetwork.TryParse(text.Trim(), out var network))
        {
            return network;
        }

        throw new FormatException($"'{text}' is not a network in the form 192.168.1.0/24.");
    }

    public static IReadOnlyList<IPNetwork> LocalNetworks()
    {
        var networks = new List<IPNetwork>();
        foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (adapter.OperationalStatus != OperationalStatus.Up || adapter.NetworkInterfaceType == NetworkInterfaceType.Loopback)
            {
                continue;
            }

            foreach (var unicast in adapter.GetIPProperties().UnicastAddresses)
            {
                if (unicast.Address.AddressFamily is AddressFamily.InterNetwork or AddressFamily.InterNetworkV6)
                {
                    networks.Add(Subnet(unicast.Address, unicast.PrefixLength));
                }
            }
        }

        return networks;
    }

    public static IPNetwork Subnet(IPAddress address, int prefixLength)
    {
        ArgumentNullException.ThrowIfNull(address);

        var bytes = address.GetAddressBytes();
        var bits = Math.Clamp(prefixLength, 0, bytes.Length * 8);
        for (var index = 0; index < bytes.Length; index++)
        {
            var kept = Math.Clamp(bits - (index * 8), 0, 8);
            bytes[index] &= (byte)(0xFF << (8 - kept));
        }

        return new IPNetwork(new IPAddress(bytes), bits);
    }

    private IReadOnlyList<IPNetwork> Local()
    {
        var now = _time.GetUtcNow();
        if (now - _cachedAt >= CacheLifetime)
        {
            _cached = _local();
            _cachedAt = now;
        }

        return _cached;
    }
}
