using System.Diagnostics;

namespace QuarterHour.Infrastructure.Processes;

/// <summary>Opens the app in the user's default browser, so the published executable is all anyone has to start.</summary>
public static class Browser
{
    private static readonly string[] AnyHost = ["0.0.0.0", "[::]", "+", "*"];

    /// <summary>
    /// The address to open from those the server listens on: plain HTTP before HTTPS (the published app has no
    /// certificate), with a wildcard host turned into localhost. Null when there is nothing a browser can open.
    /// </summary>
    public static string? AddressToOpen(IEnumerable<string> addresses)
    {
        List<Uri> candidates = addresses
            .Select(address => address.Trim())
            .Where(address => address.Length > 0)
            .Select(ToLocalhost)
            .Select(address => Uri.TryCreate(address, UriKind.Absolute, out Uri? uri) ? uri : null)
            .OfType<Uri>()
            .Where(uri => uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
            .ToList();

        Uri? chosen = candidates.FirstOrDefault(uri => uri.Scheme == Uri.UriSchemeHttp) ?? candidates.FirstOrDefault();
        return chosen?.GetLeftPart(UriPartial.Authority);
    }

    /// <summary>Opens the address with whatever the operating system uses for links. Returns false if it couldn't.</summary>
    public static bool Open(string address)
    {
        try
        {
            ProcessStartInfo start = OperatingSystem.IsWindows()
                ? new ProcessStartInfo(address) { UseShellExecute = true }
                : new ProcessStartInfo(OperatingSystem.IsMacOS() ? "open" : "xdg-open", [address]) { UseShellExecute = false };
            using Process? process = Process.Start(start);
            return true;
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException or PlatformNotSupportedException)
        {
            return false;
        }
    }

    private static string ToLocalhost(string address)
    {
        int schemeEnd = address.IndexOf("://", StringComparison.Ordinal);
        if (schemeEnd < 0)
        {
            return address;
        }

        int hostStart = schemeEnd + 3;
        foreach (string host in AnyHost)
        {
            if (address.AsSpan(hostStart).StartsWith(host, StringComparison.Ordinal))
            {
                return string.Concat(address.AsSpan(0, hostStart), "localhost", address.AsSpan(hostStart + host.Length));
            }
        }

        return address;
    }
}
