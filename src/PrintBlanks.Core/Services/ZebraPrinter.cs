using System.ComponentModel;
using System.Diagnostics;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;

namespace PrintBlanks.Core;

/// <summary>
/// Sends raw ZPL to a Zebra printer (spec §9): either straight over TCP:9100, or to an
/// OS-installed printer queue by name. Every path is raw passthrough — no driver rendering
/// touches the ZPL (RAW datatype on Windows, `lp -o raw` / CUPS elsewhere).
/// </summary>
public static class ZebraPrinter
{
    private static readonly UTF8Encoding Utf8NoBom = new(false);

    // ---- Direct network (raw TCP:9100) ----------------------------------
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

    // ---- OS-installed printer, by name ----------------------------------
    // The printer is set up once at the OS level (a local USB Zebra, a TCP/IP port,
    // or one shared from another PC); we just address it by name and send RAW bytes.

    /// <summary>Names of the printers the OS has installed, for the user to pick from.</summary>
    public static IReadOnlyList<string> ListInstalledPrinters()
    {
        try { return OperatingSystem.IsWindows() ? ListWindowsPrinters() : ListCupsPrinters(); }
        catch { return Array.Empty<string>(); }
    }

    /// <summary>Sends ZPL to a named installed printer as RAW bytes, bypassing the driver.</summary>
    public static void SendToPrinter(string printerName, string zpl)
    {
        if (string.IsNullOrWhiteSpace(printerName))
            throw new InvalidOperationException("No printer selected.");
        var bytes = Utf8NoBom.GetBytes(zpl);
        if (OperatingSystem.IsWindows()) SendWindowsRaw(printerName, bytes);
        else SendCupsRaw(printerName, bytes);
    }

    // ---- Windows: winspool with the RAW datatype (driver bypassed) -------

    private static IReadOnlyList<string> ListWindowsPrinters()
    {
        const int level = 4;             // PRINTER_INFO_4: name only, cheap to enumerate
        const int flags = 0x2 | 0x4;     // PRINTER_ENUM_LOCAL | PRINTER_ENUM_CONNECTIONS
        EnumPrinters(flags, null, level, IntPtr.Zero, 0, out int needed, out _);
        if (needed <= 0) return Array.Empty<string>();

        var buffer = Marshal.AllocHGlobal(needed);
        try
        {
            if (!EnumPrinters(flags, null, level, buffer, needed, out _, out int count))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "EnumPrinters failed.");
            var names = new List<string>(count);
            var stride = Marshal.SizeOf<PRINTER_INFO_4>();
            for (int i = 0; i < count; i++)
            {
                var info = Marshal.PtrToStructure<PRINTER_INFO_4>(buffer + i * stride);
                if (!string.IsNullOrEmpty(info.pPrinterName)) names.Add(info.pPrinterName);
            }
            return names;
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    private static void SendWindowsRaw(string printerName, byte[] bytes)
    {
        if (!OpenPrinter(printerName, out var printer, IntPtr.Zero))
            throw new Win32Exception(Marshal.GetLastWin32Error(), $"Could not open printer “{printerName}”.");
        try
        {
            var doc = new DOCINFO { pDocName = "PrintBlanks ZPL", pDataType = "RAW" };
            if (!StartDocPrinter(printer, 1, ref doc))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "StartDocPrinter failed.");
            try
            {
                if (!StartPagePrinter(printer))
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "StartPagePrinter failed.");
                var unmanaged = Marshal.AllocHGlobal(bytes.Length);
                try
                {
                    Marshal.Copy(bytes, 0, unmanaged, bytes.Length);
                    if (!WritePrinter(printer, unmanaged, bytes.Length, out int written) || written != bytes.Length)
                        throw new Win32Exception(Marshal.GetLastWin32Error(), "WritePrinter did not write all bytes.");
                }
                finally { Marshal.FreeHGlobal(unmanaged); }
                EndPagePrinter(printer);
            }
            finally { EndDocPrinter(printer); }
        }
        finally { ClosePrinter(printer); }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DOCINFO
    {
        [MarshalAs(UnmanagedType.LPWStr)] public string pDocName;
        [MarshalAs(UnmanagedType.LPWStr)] public string? pOutputFile;
        [MarshalAs(UnmanagedType.LPWStr)] public string pDataType;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PRINTER_INFO_4
    {
        [MarshalAs(UnmanagedType.LPWStr)] public string pPrinterName;
        [MarshalAs(UnmanagedType.LPWStr)] public string? pServerName;
        public uint Attributes;
    }

    [DllImport("winspool.drv", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "OpenPrinterW")]
    private static extern bool OpenPrinter(string printerName, out IntPtr printer, IntPtr defaults);

    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool ClosePrinter(IntPtr printer);

    [DllImport("winspool.drv", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "StartDocPrinterW")]
    private static extern bool StartDocPrinter(IntPtr printer, int level, ref DOCINFO docInfo);

    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool EndDocPrinter(IntPtr printer);

    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool StartPagePrinter(IntPtr printer);

    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool EndPagePrinter(IntPtr printer);

    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool WritePrinter(IntPtr printer, IntPtr buffer, int count, out int written);

    [DllImport("winspool.drv", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "EnumPrintersW")]
    private static extern bool EnumPrinters(int flags, string? name, int level, IntPtr printerEnum,
                                            int bufferSize, out int bytesNeeded, out int countReturned);

    // ---- macOS / Linux: CUPS `lp -o raw` (filter chain bypassed) ---------

    private static IReadOnlyList<string> ListCupsPrinters()
    {
        // `lpstat -e` prints one enabled destination (queue name) per line.
        var output = RunCups("lpstat", new[] { "-e" }, stdin: null, out _);
        return output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
    }

    private static void SendCupsRaw(string printerName, byte[] bytes)
    {
        RunCups("lp", new[] { "-d", printerName, "-o", "raw" }, stdin: bytes, out int exit);
        if (exit != 0)
            throw new InvalidOperationException($"lp exited with code {exit} printing to “{printerName}”.");
    }

    private static string RunCups(string file, string[] args, byte[]? stdin, out int exitCode)
    {
        var psi = new ProcessStartInfo(file)
        {
            RedirectStandardInput = stdin is not null,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);   // ArgumentList avoids any shell/quoting issues

        using var proc = Process.Start(psi)
            ?? throw new InvalidOperationException($"Could not start {file}.");
        if (stdin is not null)
        {
            using var input = proc.StandardInput.BaseStream;
            input.Write(stdin, 0, stdin.Length);
        }
        var output = proc.StandardOutput.ReadToEnd();
        _ = proc.StandardError.ReadToEnd();
        proc.WaitForExit();
        exitCode = proc.ExitCode;
        return output;
    }
}
