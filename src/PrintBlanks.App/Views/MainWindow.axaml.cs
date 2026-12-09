using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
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

        // Clicking anywhere that isn't a text box drops keyboard focus, so a
        // focused field doesn't stay highlighted after you click the background.
        // Tunnel so we see the press before the clicked control handles it.
        AddHandler(PointerPressedEvent, OnBackgroundPressed, RoutingStrategies.Tunnel);
    }

    private void OnBackgroundPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Source is Visual v && v.FindAncestorOfType<TextBox>(includeSelf: true) is null)
            FocusManager?.Focus(null);   // Avalonia clears focus when focused to null.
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
