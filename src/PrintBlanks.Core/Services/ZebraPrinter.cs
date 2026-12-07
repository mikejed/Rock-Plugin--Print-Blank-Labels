using System.Diagnostics;
using System.Net.Sockets;
using System.Text;

namespace PrintBlanks.Core;

public enum PrinterTarget { Network, Share }

/// <summary>Sends raw ZPL to a Zebra printer over TCP:9100 or a Windows printer share (spec §9).</summary>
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

    public static void SendToShare(string uncPath, string zpl)
    {
        var tmp = Path.Combine(Path.GetTempPath(), $"pbl_{Guid.NewGuid():N}.zpl");
        File.WriteAllText(tmp, zpl, Utf8NoBom);
        try
        {
            var psi = new ProcessStartInfo("cmd.exe", $"/c copy /b \"{tmp}\" \"{uncPath}\"")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardError = true
            };
            using var p = Process.Start(psi) ?? throw new InvalidOperationException("Could not start copy.");
            p.WaitForExit();
            if (p.ExitCode != 0)
                throw new InvalidOperationException($"Copy to printer share failed: {p.StandardError.ReadToEnd()}");
        }
        finally
        {
            try { File.Delete(tmp); } catch { /* ignore */ }
        }
    }
}
