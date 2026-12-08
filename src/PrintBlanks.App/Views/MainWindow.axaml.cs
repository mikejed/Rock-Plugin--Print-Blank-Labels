using FluentAvalonia.UI.Controls;
using FluentAvalonia.UI.Windowing;

namespace PrintBlanks.App.Views;

public partial class MainWindow : FAAppWindow
{
    private readonly MainViewModel _vm = new();

    public MainWindow()
    {
        InitializeComponent();
        DataContext = _vm;

        _vm.LoadFromServerRequested += OnLoadFromServer;
        _vm.ConfirmAsync = ConfirmAsync;
        _vm.ShowErrorAsync = ShowErrorAsync;
        Closing += (_, _) => _vm.Save();
    }

    private async void OnLoadFromServer()
    {
        var dlg = new ServerDialog(_vm.ServerAddress, _vm.Username);
        var ok = await dlg.ShowDialog<bool>(this);
        if (!ok) return;

        if (!string.IsNullOrWhiteSpace(dlg.ServerUsed)) _vm.ServerAddress = dlg.ServerUsed;
        if (!string.IsNullOrWhiteSpace(dlg.UsernameUsed)) _vm.Username = dlg.UsernameUsed;
        _vm.AddServerLabels(dlg.Result);
    }

    private async Task<bool> ConfirmAsync(string message)
    {
        var dlg = new FAContentDialog
        {
            Title = "Print",
            Content = message,
            PrimaryButtonText = "Print",
            CloseButtonText = "Cancel",
            DefaultButton = FAContentDialogButton.Primary
        };
        return await dlg.ShowAsync(this) == FAContentDialogResult.Primary;
    }

    private async Task ShowErrorAsync(string message)
    {
        var dlg = new FAContentDialog
        {
            Title = "Print failed",
            Content = message,
            CloseButtonText = "OK"
        };
        await dlg.ShowAsync(this);
    }
}
