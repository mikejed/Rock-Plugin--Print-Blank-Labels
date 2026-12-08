using System.Net.Sockets;
using System.Text;

namespace PrintBlanks.Core;

public enum PrinterTarget { Network, Share }

/// <summary>Sends raw ZPL to a Zebra printer over TCP:9100 or an OS-visible share (spec §9).</summary>
public static class ZebraPrinter
{
    private static readonly UTF8Encoding Utf8NoBom = new(false);

    public static void SendTcp(string host, string zpl, int port = 9100, int timeoutSeconds = 5)
    {
        using var client = new TcpClient { SendTimeout = timeoutSeconds * 1000 };
        if (!client.ConnectAsync(host, port).Wait(TimeSpan.FromSeconds(timeoutSeconds)))
            throw new InvalidOperationException($"Could not connect to {host}:{port} within {timeoutSeconds}s.");
        using var ns = client.GetStream();
        var bytes = Utf8NoBom.GetBytes(zpl);
        ns.Write(bytes, 0, bytes.Length);
        ns.Flush();
    }

    public static void SendToShare(string sharePath, string zpl)
    {
        var bytes = Utf8NoBom.GetBytes(zpl);
        // Write the ZPL straight to the share the OS can see — cross-platform, no shell.
        // A mounted file-share folder (\\host\share on Windows, /Volumes/share on macOS) gets a
        // uniquely named job file; a direct file or printer-share endpoint is written in place.
        var target = Directory.Exists(sharePath)
            ? Path.Combine(sharePath, $"pbl_{Guid.NewGuid():N}.zpl")
            : sharePath;
        File.WriteAllBytes(target, bytes);
    }
}
