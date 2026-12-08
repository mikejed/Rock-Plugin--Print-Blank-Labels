using Avalonia;

namespace PrintBlanks.Desktop;

/// <summary>
/// The single desktop head for all five RIDs (win-x64/x86/arm64, osx-x64/arm64). It only wires
/// the Avalonia entry point; the entire UI lives in the shared PrintBlanks.App project.
/// </summary>
internal static class Program
{
    // STAThread is required on Windows (clipboard, drag-drop, file dialogs). Harmless elsewhere.
    [STAThread]
    public static void Main(string[] args) =>
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<PrintBlanks.App.App>()
            .UsePlatformDetect()
            .LogToTrace();
}
