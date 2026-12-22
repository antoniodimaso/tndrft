using System.Text.Json.Nodes;
using tndrft.Avalonia.Editor;
using tndrft.Domain.Styling;
using tndrft.Presentation.Abstractions;
using Xunit;

namespace tndrft.ArchitectureChecks;

public sealed partial class ArchitectureComplianceTests
{
    [Fact]
    public void EditorFocusIsRestoredAcrossNativeAndDocumentLayers()
    {
        var root = FindRepositoryRoot();
        var commands = File.ReadAllText(Path.Combine(
            root, "src", "tndrft.Avalonia", "Editor", "EditorCommandCoordinator.cs"));
        var pluginUi = File.ReadAllText(Path.Combine(
            root, "src", "tndrft.Avalonia", "Views", "PluginUiCoordinator.cs"));

        Xunit.Assert.Contains("lifecycle.WebView?.Focus()", commands, StringComparison.Ordinal);
        Xunit.Assert.Contains("EditorMessageTypes.Focus", commands, StringComparison.Ordinal);
        Xunit.Assert.Contains("finally", pluginUi, StringComparison.Ordinal);
        Xunit.Assert.Contains("focusEditor();", pluginUi, StringComparison.Ordinal);
    }
}

public sealed class EditorCommandTests
{
    [Theory]
    [InlineData(EditorAction.Undo, "undo")]
    [InlineData(EditorAction.Redo, "redo")]
    [InlineData(EditorAction.Cut, "cut")]
    [InlineData(EditorAction.Copy, "copy")]
    [InlineData(EditorAction.Paste, "paste")]
    [InlineData(EditorAction.SelectAll, "selectAll")]
    [InlineData(EditorAction.ToggleBold, "toggleBold")]
    [InlineData(EditorAction.ToggleItalic, "toggleItalic")]
    [InlineData(EditorAction.ToggleUnderline, "toggleUnderline")]
    [InlineData(EditorAction.ToggleStrikethrough, "toggleStrike")]
    [InlineData(EditorAction.AlignLeft, "alignLeft")]
    [InlineData(EditorAction.AlignCenter, "alignCenter")]
    [InlineData(EditorAction.AlignRight, "alignRight")]
    [InlineData(EditorAction.ToggleBulletList, "toggleBulletList")]
    [InlineData(EditorAction.ToggleOrderedList, "toggleOrderedList")]
    public void DesktopActionsUseTheExpectedProtocolCommand(EditorAction action, string identifier)
        => AssertPayload(new EditorCommand.Perform(action), identifier, null);

    [Theory]
    [InlineData(ParagraphRole.Normal, "normal")]
    [InlineData(ParagraphRole.Title, "title")]
    [InlineData(ParagraphRole.Heading1, "heading1")]
    [InlineData(ParagraphRole.Heading2, "heading2")]
    [InlineData(ParagraphRole.Heading3, "heading3")]
    [InlineData(ParagraphRole.Quote, "quote")]
    [InlineData(ParagraphRole.Caption, "caption")]
    public void ParagraphRolesUseCanonicalProtocolValues(ParagraphRole role, string argument)
        => AssertPayload(new EditorCommand.SetParagraphRole(role), "setParagraphRole", JsonValue.Create(argument));

    [Fact]
    public void FormattingCommandsPreserveTheirPayloadTypes()
    {
        AssertPayload(new EditorCommand.SetFontFamily("Segoe UI"), "setFontFamily", JsonValue.Create("Segoe UI"));
        AssertPayload(new EditorCommand.SetFontSize(11.5), "setFontSize", JsonValue.Create(11.5));
        AssertPayload(new EditorCommand.SetTextColor("#010203"), "setColor", JsonValue.Create("#010203"));
        AssertPayload(new EditorCommand.SetHighlight("#AABBCC"), "setHighlight", JsonValue.Create("#AABBCC"));
        AssertPayload(new EditorCommand.SetHighlight(null), "unsetHighlight", null);
    }

    private static void AssertPayload(EditorCommand command, string identifier, JsonNode? argument)
    {
        var payload = EditorCommandCoordinator.ToProtocolCommand(command).ToJson();
        Assert.Equal(identifier, payload["command"]?.GetValue<string>());
        Assert.True(JsonNode.DeepEquals(argument, payload["argument"]));
    }
}
