using Xunit;

namespace MERD.ArchitectureChecks;

public sealed partial class MerdArchitectureTests
{
    [Fact]
    public void DecomposedDictionaryWorkflowKeepsEditorAndPanelContracts()
    {
        CheckDictionaryDefinitionEditorRoundTrip();
        CheckDictionaryEditorMessageContract();
        CheckEditorListsRejectBlockContent();
        CheckPluginPanelLifetime();
    }

    [Fact]
    public void DecomposedDocumentWorkflowKeepsNavigationAndRecoveryContracts()
    {
        CheckLatestNavigationWins();
        CheckDocumentRecoveryLifecycle();
        CheckFailedSavePreservesSession();
    }
}
