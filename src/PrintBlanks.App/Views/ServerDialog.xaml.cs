using System.Collections.Generic;
using System.Linq;
using System.Windows;
using PrintBlanks.Core;
using Wpf.Ui.Controls;

namespace PrintBlanks.App;

public sealed class ServerLabelItem
{
    public LabelSummary Summary { get; init; } = null!;
    public string Display { get; init; } = "";
    public bool IsDesigned { get; init; }
    public bool Selected { get; set; }
}

public partial class ServerDialog : FluentWindow
{
    private RockApiClient? _client;

    public List<(string Name, string Content, DesignedLabel Label, List<FieldState> States)> Result { get; } = new();
    public string ServerUsed { get; private set; } = "";
    public string UsernameUsed { get; private set; } = "";

    public ServerDialog(string server, string username)
    {
        InitializeComponent();
        ServerBox.Text = server;
        UserBox.Text = username;
        Loaded += (_, _) => PassBox.Focus();
    }

    private async void GetLabels_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            StatusText.Text = "Connecting…";
            _client?.Dispose();
            _client = new RockApiClient(ServerBox.Text);
            await _client.LoginAsync(UserBox.Text, PassBox.Password);

            var labels = await _client.ListLabelsAsync();
            LabelsList.ItemsSource = labels
                .OrderBy(l => l.IsSystem).ThenBy(l => l.Name)
                .Select(l => new ServerLabelItem
                {
                    Summary = l,
                    IsDesigned = l.Format == LabelFormat.Designed,
                    Display = $"{l.Name}   ({l.Format}, {l.Type})" + (l.Format == LabelFormat.Designed ? "" : "  — ZPL format not yet supported")
                })
                .ToList();

            ServerUsed = ServerBox.Text;
            UsernameUsed = UserBox.Text;
            StatusText.Text = $"{labels.Count} label(s). Check the ones to load.";
        }
        catch (System.Exception ex)
        {
            StatusText.Text = "Error: " + ex.Message;
        }
    }

    private async void LoadSelected_Click(object sender, RoutedEventArgs e)
    {
        if (_client is null) { StatusText.Text = "Get labels first."; return; }

        var items = (LabelsList.ItemsSource as IEnumerable<ServerLabelItem>)?
            .Where(i => i.Selected && i.IsDesigned).ToList() ?? new List<ServerLabelItem>();
        if (items.Count == 0) { StatusText.Text = "Nothing selected (Designed labels only)."; return; }

        try
        {
            StatusText.Text = "Loading…";
            foreach (var it in items)
            {
                var content = await _client.GetLabelAsync(it.Summary.Id);
                var label = DesignedLabel.Parse(content);
                Result.Add((it.Summary.Name, content, label, FieldStateFactory.ForLabel(label)));
            }
            DialogResult = true;
            Close();
        }
        catch (System.Exception ex)
        {
            StatusText.Text = "Error: " + ex.Message;
        }
    }

    protected override void OnClosed(System.EventArgs e)
    {
        _client?.Dispose();
        base.OnClosed(e);
    }
}
