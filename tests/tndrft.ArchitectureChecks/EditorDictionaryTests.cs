using Xunit;

namespace tndrft.ArchitectureChecks;

public sealed partial class ArchitectureComplianceTests
{
    [Fact] public void EditorLoadPayloadExcludesAssetBytes() => CheckEditorLoadPayloadExcludesAssets();
    [Fact] public void EditorMappingRejectsLossyContent() => CheckEditorMappingRejectsLossyContent();
    [Fact] public void EditorListsRejectBlockContentWithoutBreakingTheBridge() => CheckEditorListsRejectBlockContent();
    [Fact] public void EditorListIdentifiersRemainStable() => CheckEditorListIdentifiers();
    [Fact] public void EditorInlineIdentifiersRemainStable() => CheckEditorInlineIdentifiers();
    [Fact] public void DictionaryDefinitionEditorRoundTripRemainsReadable() => CheckDictionaryDefinitionEditorRoundTrip();
    [Fact] public void DictionaryEditorMessagesAreTypedAndPageScoped() => CheckDictionaryEditorMessageContract();
    [Fact] public void PluginPanelLifetimeIsExplicit() => CheckPluginPanelLifetime();
    [Fact]
    public void FormattingToolbarDoesNotCaptureEditorFocus()
    {
        var path = Path.Combine(FindRepositoryRoot(), "src", "tndrft.Avalonia", "App.axaml");
        var markup = File.ReadAllText(path);

        AssertToolbarStyleDoesNotCaptureFocus(markup, "Button.toolbar");
        AssertToolbarStyleDoesNotCaptureFocus(markup, "ToggleButton.toolbar");
    }

    [Fact] public void EditorCommandsUseAValidatedSchema() => CheckEditorCommandSchema();
    [Fact] public void EditorIncrementalUpdatesUseAValidatedSchema() => CheckEditorIncrementalUpdateSchema();
    [Fact] public void EditorQueueAppliesBackpressureAndRecoveryPolicy() => CheckEditorQueuePolicy();
    [Fact] public void EditorGatewayOwnsPageStateAndTasksExplicitly() => CheckEditorGatewayResponsibilities();
    [Fact] public void EditorSnapshotTransfersAreBounded() => CheckEditorSnapshotTransfers();
    [Fact] public void EquivalentTiptapRoundTripKeepsPageClean() => CheckEquivalentTiptapRoundTripKeepsPageInstance();

    [Fact]
    public void DictionaryDecorationsMergeChangedRangesBeforeTraversing()
    {
        var root = FindRepositoryRoot();
        var script = File.ReadAllText(Path.Combine(
            root, "src", "tndrft.Plugins", "tndrft.Plugin.Dictionary", "bundle", "editor", "dictionary.js"));

        Xunit.Assert.Contains("function mergeRanges(ranges)", script, StringComparison.Ordinal);
        Xunit.Assert.Contains("return mergeRanges(ranges)", script, StringComparison.Ordinal);
        Xunit.Assert.Contains(
            "doc.nodesBetween(ranges[0].from, ranges[ranges.length - 1].to",
            script,
            StringComparison.Ordinal);
    }

    private static void AssertToolbarStyleDoesNotCaptureFocus(string markup, string selector)
    {
        var start = markup.IndexOf($"<Style Selector=\"{selector}\">", StringComparison.Ordinal);
        Xunit.Assert.True(start >= 0, $"Missing toolbar style '{selector}'.");
        var end = markup.IndexOf("</Style>", start, StringComparison.Ordinal);
        Xunit.Assert.True(end > start, $"Toolbar style '{selector}' is incomplete.");
        var style = markup[start..end];
        Xunit.Assert.Contains("<Setter Property=\"Focusable\" Value=\"False\" />", style, StringComparison.Ordinal);
    }
}
