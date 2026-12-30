using System.Net;
using System.Net.Sockets;
using NetVanguard.Core.Models;

namespace NetVanguard.Daemon.Services;

public interface IAddressResolver
{
    /// <summary>The addresses of a domain. Empty when it has none or the DNS server did not answer.</summary>
    IReadOnlyList<IPAddress> Resolve(string domain);
}

public sealed class AddressResolver : IAddressResolver
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    public IReadOnlyList<IPAddress> Resolve(string domain)
    {
        using var timeout = new CancellationTokenSource(Timeout);
        try
        {
            return Dns.GetHostAddressesAsync(domain, timeout.Token).GetAwaiter().GetResult().Where(EndpointTarget.IsRemote).ToList();
        }
        catch (Exception ex) when (ex is SocketException or OperationCanceledException)
        {
            return [];
        }
    }
}
