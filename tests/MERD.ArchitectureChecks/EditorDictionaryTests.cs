using Xunit;

namespace MERD.ArchitectureChecks;

public sealed partial class MerdArchitectureTests
{
    [Fact] public void EditorLoadPayloadExcludesAssetBytes() => CheckEditorLoadPayloadExcludesAssets();
    [Fact] public void EditorMappingRejectsLossyContent() => CheckEditorMappingRejectsLossyContent();
    [Fact] public void EditorListsRejectBlockContentWithoutBreakingTheBridge() => CheckEditorListsRejectBlockContent();
    [Fact] public void EditorListIdentifiersRemainStable() => CheckEditorListIdentifiers();
    [Fact] public void EditorInlineIdentifiersRemainStable() => CheckEditorInlineIdentifiers();
    [Fact] public void DictionaryDefinitionEditorRoundTripRemainsReadable() => CheckDictionaryDefinitionEditorRoundTrip();
    [Fact] public void DictionaryEditorMessagesAreTypedAndPageScoped() => CheckDictionaryEditorMessageContract();
    [Fact] public void PluginPanelLifetimeIsExplicit() => CheckPluginPanelLifetime();
    [Fact] public void EditorCommandsUseAValidatedSchema() => CheckEditorCommandSchema();
    [Fact] public void EditorIncrementalUpdatesUseAValidatedSchema() => CheckEditorIncrementalUpdateSchema();
    [Fact] public void EditorQueueAppliesBackpressureAndRecoveryPolicy() => CheckEditorQueuePolicy();
    [Fact] public void EditorGatewayOwnsPageStateAndTasksExplicitly() => CheckEditorGatewayResponsibilities();
    [Fact] public void EditorSnapshotTransfersAreBounded() => CheckEditorSnapshotTransfers();
    [Fact] public void EquivalentTiptapRoundTripKeepsPageClean() => CheckEquivalentTiptapRoundTripKeepsPageInstance();
}
