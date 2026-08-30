using Xunit;

namespace MERD.ArchitectureChecks;

public sealed partial class ArchitectureComplianceTests
{
    [Fact] public void PackageRoundTripWithoutPlugin() => CheckPackageRoundTrip();
    [Fact] public void CanonicalDocumentSmokeTest() => CheckCanonicalDocumentSmokeTest();
    [Fact] public void PackageReplacementIsAtomicAndSemantic() => CheckAtomicPackageReplacement();
    [Fact] public void V10PersistenceAndAssetStorageAreInternal() => CheckStorageBoundaries();
    [Fact] public void PackageWriterLimits() => CheckPackageWriterLimits();
    [Fact] public Task CorruptPackagesAreRejectedDeterministically() => CheckCorruptPackages();
    [Fact] public Task FuzzedPackagesAreRejectedWithoutEscapingSafetyLimits() => CheckFuzzedPackages();
    [Fact] public void ImportValidationBeforeSessionReplacement() => CheckImportValidation();
    [Fact] public void AssetPreparationIsTransactional() => CheckAssetPreparation();
    [Fact] public void PageScopedAssetInventory() => CheckPageScopedAssets();
    [Fact] public void DocumentRecoveryLifecycle() => CheckDocumentRecoveryLifecycle();
    [Fact] public void FailedSavePreservesLiveSession() => CheckFailedSavePreservesSession();
    [Fact] public void ConcurrentEditsRemainDirtyAfterSave() => CheckConcurrentEditDuringSave();
    [Fact] public void LatestNavigationRequestWins() => CheckLatestNavigationWins();
    [Fact] public void StructuralDeletionInvalidatesEditorPage() => CheckStructuralDeletionInvalidatesEditorPage();
    [Fact] public void OperationCancellationIsPreserved() => CheckCancellationPropagation();
    [Fact] public void ExportUsesAnIsolatedSnapshot() => CheckExportSnapshotIsolation();
    [Fact] public void SnapshotsShareImmutableAssets() => CheckSnapshotAssetSharing();
    [Fact] public Task AssetsExposeStreamingContent() => CheckAssetStreamingContent();
    [Fact] public void PluginAssetReferencesAreExplicit() => CheckExplicitPluginAssetReferences();
    [Fact] public void DiagnosticLogsAreStructuredAndRedacted() => CheckDiagnosticLogging();
    [Fact] public void CommonMarkImportAndExportLimitations() => CheckMarkdownInterchange();
    [Fact] public void AtomicExportWithSidecarArtifacts() => CheckAtomicSidecarExport();
    [Fact] public void MalformedSidecarArtifactsDoNotReplaceDocument() => CheckMalformedSidecarExport();
    [Fact] public void PdfExportUsesBundledFonts() => CheckPortablePdfExport();
}
