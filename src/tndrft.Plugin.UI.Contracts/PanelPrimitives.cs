using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace tndrft.Plugin.UI.Contracts;

public sealed class PanelSearchHeader : Border
{
    public PanelSearchHeader(string title, string placeholderText)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentException.ThrowIfNullOrWhiteSpace(placeholderText);

        Title = new TextBlock { Text = title, FontWeight = FontWeight.SemiBold };
        Summary = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        SearchBox = new TextBox { PlaceholderText = placeholderText };

        var heading = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        heading.Children.Add(Title);
        Grid.SetColumn(Summary, 1);
        heading.Children.Add(Summary);

        var content = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto") };
        SemanticTheme.BindRequired(content, Grid.RowSpacingProperty, PluginSemanticResources.StandardSpacing);
        content.Children.Add(heading);
        Grid.SetRow(SearchBox, 1);
        content.Children.Add(SearchBox);
        Child = content;
        SemanticTheme.BindRequired(this, PaddingProperty, PluginSemanticResources.ContentPadding);
    }

    public TextBlock Title { get; }
    public TextBlock Summary { get; }
    public TextBox SearchBox { get; }
}

public sealed class PanelEmptyState : TextBlock
{
    public PanelEmptyState()
    {
        TextWrapping = TextWrapping.Wrap;
        SemanticTheme.BindRequired(this, MarginProperty, PluginSemanticResources.DetailPadding);
        SemanticTheme.BindBrush(this, ForegroundProperty, "MutedTextBrush");
    }
}

public sealed class PanelLinkButton : Button
{
    public PanelLinkButton(string text, string? tooltip = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        var label = new TextBlock { Text = text };
        SemanticTheme.BindBrush(label, TextBlock.ForegroundProperty, "SelectionBrush");
        Content = label;
        BorderThickness = new Thickness(0);
        SemanticTheme.BindRequired(this, PaddingProperty, PluginSemanticResources.CompactPadding);
        SemanticTheme.BindRequired(this, MinHeightProperty, PluginSemanticResources.CompactControlHeight);
        SemanticTheme.BindBrush(this, BackgroundProperty, "TransparentBrush");
        SemanticTheme.BindBrush(this, BorderBrushProperty, "TransparentBrush");
        ToolTip.SetTip(this, tooltip ?? text);
    }
}
