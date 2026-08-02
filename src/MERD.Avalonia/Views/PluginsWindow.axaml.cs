using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using MERD.Application.Abstractions;
using MERD.Avalonia.Services;
using MERD.Extensibility.Contracts;

namespace MERD.Avalonia.Views;

public sealed partial class PluginsWindow : Window
{
    private readonly IMerdPluginCatalog _catalog;
    private readonly IErrorHandler _errors;
    private readonly IMessageService _messages;
    private bool _rebuilding;

    public PluginsWindow(IMerdPluginCatalog catalog, IErrorHandler errors, IMessageService messages)
    {
        _catalog = catalog;
        _errors = errors;
        _messages = messages;
        InitializeComponent();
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
                    ColumnDefinitions = ColumnDefinitions.Parse("70,*,120,170,100"),
                    Margin = new Thickness(8, 7)
                };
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
                    Text = "No plug-ins were discovered.",
                    Margin = new Thickness(12),
                    Foreground = global::Avalonia.Media.Brushes.Gray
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
            if (enabled && entry.Origin == MerdPluginOrigin.External && !entry.ConfiguredEnabled)
            {
                var trusted = await _messages.ConfirmAsync(
                    $"Enable external plug-in '{entry.Metadata.Name}' from:\n{entry.PackagePath}\n\nPlug-ins can execute code with your user permissions. Continue only if you trust the package and its source.",
                    "Trust external plug-in");
                if (!trusted)
                {
                    RebuildRows();
                    return;
                }
            }
            await _catalog.SetEnabledAsync(pluginId, enabled);
            RebuildRows();
        }
        catch (Exception exception) when (ExceptionPolicy.IsRecoverable(exception))
        {
            _errors.Report(exception, $"save setting for plug-in '{pluginId}'");
            RebuildRows();
        }
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();
}
