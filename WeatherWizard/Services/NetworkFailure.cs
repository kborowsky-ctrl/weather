using System.Net.Sockets;

namespace WeatherWizard.Services;

public static class NetworkFailure
{
    /// <summary>True for offline / DNS / unreachable host failures.</summary>
    public static bool IsOffline(Exception ex)
    {
        for (Exception? e = ex; e is not null; e = e.InnerException)
        {
            if (e is SocketException)
                return true;

            if (e is HttpRequestException)
                return true;

            var msg = e.Message;
            if (msg.Contains("No such host", StringComparison.OrdinalIgnoreCase)
                || msg.Contains("nodename nor servname", StringComparison.OrdinalIgnoreCase)
                || msg.Contains("Name or service not known", StringComparison.OrdinalIgnoreCase)
                || msg.Contains("network is unreachable", StringComparison.OrdinalIgnoreCase)
                || msg.Contains("actively refused", StringComparison.OrdinalIgnoreCase)
                || msg.Contains("failed to respond", StringComparison.OrdinalIgnoreCase)
                || msg.Contains("Unable to connect", StringComparison.OrdinalIgnoreCase)
                || msg.Contains("Could not resolve", StringComparison.OrdinalIgnoreCase)
                || msg.Contains("host is unknown", StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }
}
