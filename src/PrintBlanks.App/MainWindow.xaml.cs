using System.Windows.Input;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace PrintBlanks.App;

public partial class MainWindow : FluentWindow
{
    private readonly MainViewModel _vm = new();

    public MainWindow()
    {
        InitializeComponent();
        DataContext = _vm;

        // Follow the Windows light/dark setting, live.
        ApplicationThemeManager.ApplySystemTheme();
        SystemThemeWatcher.Watch(this);

        _vm.LoadFromServerRequested += OnLoadFromServer;
        Closing += (_, _) => _vm.Save();
    }

    // A click on the card's background bubbles up here only when no control handled it
    // (controls mark their own clicks), so this blurs the focused input without touching them.
    private void Background_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) =>
        CenterContent.Focus();   // moving focus off the input fully resets it (clear button, border)

    private void OnLoadFromServer()
    {
        var dlg = new ServerDialog(_vm.ServerAddress, _vm.Username) { Owner = this };
        if (dlg.ShowDialog() == true)
        {
            if (!string.IsNullOrWhiteSpace(dlg.ServerUsed)) _vm.ServerAddress = dlg.ServerUsed;
            if (!string.IsNullOrWhiteSpace(dlg.UsernameUsed)) _vm.Username = dlg.UsernameUsed;
            _vm.AddServerLabels(dlg.Result);
        }
    }
}
