using Xunit;

namespace tndrft.ArchitectureChecks;

public sealed partial class ArchitectureComplianceTests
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
    public async Task DecomposedDocumentWorkflowKeepsNavigationAndRecoveryContracts()
    {
        await CheckLatestNavigationWins();
        await CheckDocumentRecoveryLifecycle();
        await CheckFailedSavePreservesSession();
    }
}
