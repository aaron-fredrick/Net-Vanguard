using System.Net;
using System.Net.Sockets;

namespace NetVanguard.Core.Models;

/// <summary>A domain, address or address range to block. Create it with <see cref="Parse"/>, which also checks it.</summary>
public sealed record EndpointTarget
{
    // Wider ranges would cut off a large part of the internet by a typing mistake.
    private const int ShortestIPv4Prefix = 8;
    private const int ShortestIPv6Prefix = 16;

    private EndpointTarget(string name, bool isDomain) => (Name, IsDomain) = (name, isDomain);

    /// <summary>In one fixed form, so that the same target always has the same name.</summary>
    public string Name { get; }
    public bool IsDomain { get; }

    /// <summary>Accepts example.com, a web address, 203.0.113.5, 2001:db8::1 or 203.0.113.0/24.</summary>
    /// <exception cref="ArgumentException">Says what is wrong, in words for the user.</exception>
    public static EndpointTarget Parse(string text)
    {
        text = text.Trim();
        if (TryParseRange(text, out var range)) return FromRange(range);

        string address = text.Contains("://") ? text : $"https://{text}";
        if (Uri.TryCreate(address, UriKind.Absolute, out var uri))
        {
            // Only as typed: .NET turns "1234" into the address 0.0.4.210.
            if (text.Contains(uri.IdnHost) && TryParseRange(uri.IdnHost, out range)) return FromRange(range);
            if (uri.HostNameType == UriHostNameType.Dns && uri.IdnHost.TrimEnd('.').Contains('.')) return FromDomain(uri.IdnHost);
        }
        throw new ArgumentException("Enter a domain such as example.com, or an IP address such as 203.0.113.5.");
    }

    /// <summary>False for addresses that mean this PC or nothing, which some DNS servers return for sites they block.</summary>
    public static bool IsRemote(IPAddress address) =>
        !IPAddress.IsLoopback(address) && !address.Equals(IPAddress.Any) && !address.Equals(IPAddress.IPv6Any);

    private static EndpointTarget FromDomain(string host)
    {
        string name = host.TrimEnd('.').ToLowerInvariant();
        // Both forms are blocked together.
        return new EndpointTarget(name.StartsWith("www.") && name.Count(c => c == '.') > 1 ? name[4..] : name, isDomain: true);
    }

    private static EndpointTarget FromRange(IPNetwork range)
    {
        bool isIPv4 = range.BaseAddress.AddressFamily == AddressFamily.InterNetwork;
        if (range.PrefixLength < (isIPv4 ? ShortestIPv4Prefix : ShortestIPv6Prefix) || !IsRemote(range.BaseAddress))
            throw new ArgumentException("That covers this PC or too much of the internet. Enter a smaller range.");

        bool isSingleAddress = range.PrefixLength == (isIPv4 ? 32 : 128);
        return new EndpointTarget(isSingleAddress ? range.BaseAddress.ToString() : range.ToString(), isDomain: false);
    }

    private static bool TryParseRange(string text, out IPNetwork range)
    {
        if (IPNetwork.TryParse(text, out range)) return true;
        // .NET also reads "1234" as an IPv4 address.
        if (!IPAddress.TryParse(text, out var address) || (address.AddressFamily == AddressFamily.InterNetwork && address.ToString() != text)) return false;

        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        address = new IPAddress(address.GetAddressBytes()); // Drops the "%12" of a local IPv6 address.
        range = new IPNetwork(address, address.GetAddressBytes().Length * 8);
        return true;
    }
}
