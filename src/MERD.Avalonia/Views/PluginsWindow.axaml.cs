using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using MERD.Application.Abstractions;
using MERD.Avalonia.Controls;
using MERD.Avalonia.Docking;
using MERD.Avalonia.Services;
using MERD.Extensibility.Contracts;

namespace MERD.Avalonia.Views;

public sealed partial class PluginsWindow : FixedPanelHostWindow
{
    private const string InstalledPanelId = "installed";
    private readonly IPluginCatalog _catalog;
    private readonly IErrorHandler _errors;
    private readonly IMessageService _messages;
    private bool _rebuilding;

    public PluginsWindow(
        IPluginCatalog catalog,
        IErrorHandler errors,
        IMessageService messages)
    {
        _catalog = catalog;
        _errors = errors;
        _messages = messages;
        InitializeComponent();
        var content = PanelContent
            ?? throw new PanelHostingContractException("Plug-in management panel content is not configured.");
        PanelHost.AddPanel(new PanelRegistration(
            new PanelInstance(
                new PanelDefinition(InstalledPanelId, "Installed plug-ins"),
                content,
                PanelLifetime.External),
            PanelHostingPolicy.Fixed()));
        PanelHost.SelectPanel(InstalledPanelId);
        RebuildRows();
    }

    private void RebuildRows()
    {
        _rebuilding = true;
        try
        {
            PluginRows.Children.Clear();
            foreach (var entry in _catalog.Entries)
            {
                var enabled = new CheckBox
                {
                    IsChecked = entry.ConfiguredEnabled,
                    Tag = entry.Metadata.Id,
                    HorizontalAlignment = global::Avalonia.Layout.HorizontalAlignment.Center,
                    VerticalAlignment = global::Avalonia.Layout.VerticalAlignment.Center
                };
                enabled.IsCheckedChanged += OnEnabledChanged;

                var row = new Grid
                {
                    ColumnDefinitions = ColumnDefinitions.Parse("70,*,100,170,100"),
                    Margin = new Thickness(8, 7)
                };
                row.Tag = entry.Metadata.Id;
                row.Children.Add(enabled);
                row.Children.Add(Cell(entry.Metadata.Name, 1));
                row.Children.Add(Cell(entry.Origin.ToString(), 2));
                row.Children.Add(Cell(entry.Metadata.Author, 3));
                row.Children.Add(Cell(entry.Metadata.Version.ToString(), 4));
                ToolTip.SetTip(row, entry.Diagnostic ?? $"State: {entry.State}");
                PluginRows.Children.Add(row);
                PluginRows.Children.Add(new Separator());
            }

            if (_catalog.Entries.Count == 0)
            {
                PluginRows.Children.Add(new TextBlock
                {
                    Text = "No plug-ins found.",
                    Margin = new Thickness(12),
                    Foreground = UiThemeService.GetBrush("MutedTextBrush")
                });
            }
            RestartMessage.IsVisible = _catalog.Entries.Any(entry => entry.RestartRequired);
        }
        finally
        {
            _rebuilding = false;
        }
    }

    private static TextBlock Cell(string text, int column)
    {
        var cell = new TextBlock { Text = text, TextTrimming = global::Avalonia.Media.TextTrimming.CharacterEllipsis };
        Grid.SetColumn(cell, column);
        return cell;
    }

    private async void OnEnabledChanged(object? sender, RoutedEventArgs e)
    {
        if (_rebuilding || sender is not CheckBox { Tag: string pluginId, IsChecked: bool enabled }) return;
        try
        {
            var entry = _catalog.Entries.First(item => item.Metadata.Id == pluginId);
            if (enabled && entry.Origin == PluginOrigin.External && !entry.ConfiguredEnabled)
            {
                var trusted = await _messages.ConfirmAsync(
                    $"Enable '{entry.Metadata.Name}'?\n\n{entry.PackagePath}\n\nThis code runs with your user permissions. Continue only if you trust its source.",
                    "Trust plug-in");
                if (!trusted)
                {
                    RebuildRows();
                    return;
                }
            }
            await _catalog.SetEnabledAsync(pluginId, enabled);
            RebuildRows();
        }
        catch (Exception exception) when (ExceptionPolicy.IsOperational(exception))
        {
            _errors.Report(exception, $"save setting for plug-in '{pluginId}'");
            RebuildRows();
        }
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();
}
