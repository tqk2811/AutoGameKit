using System.Net;
using System.Net.Sockets;

namespace AutoGameKit.Qdrant.Hosting.Helpers;

/// <summary>
/// Asks the OS for a free TCP port by binding port 0. The port is released before Qdrant takes it, so a
/// race is possible (rare); startup then fails and the host reports it.
/// </summary>
internal static class FreePortFinder
{
    public static int Find(params int[] exclude)
    {
        for (int attempt = 0; attempt < 20; attempt++)
        {
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            if (!exclude.Contains(port))
                return port;
        }

        throw new InvalidOperationException("Could not find a free TCP port.");
    }
}
