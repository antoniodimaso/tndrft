using Xunit;

namespace tndrft.ArchitectureChecks;

public sealed partial class ArchitectureComplianceTests
{
    [Fact] public void PackageRoundTripWithoutPlugin() => CheckPackageRoundTrip();
    [Fact] public void CanonicalDocumentSmokeTest() => CheckCanonicalDocumentSmokeTest();
    [Fact] public void PackageReplacementIsAtomicAndSemantic() => CheckAtomicPackageReplacement();
    [Fact] public void V10PersistenceAndAssetStorageAreInternal() => CheckStorageBoundaries();
    [Fact] public void PackageWriterLimits() => CheckPackageWriterLimits();
    [Fact] public Task CorruptPackagesAreRejectedDeterministically() => CheckCorruptPackages();
    [Fact] public Task FuzzedPackagesAreRejectedWithoutEscapingSafetyLimits() => CheckFuzzedPackages();
    [Fact] public Task ImportValidationBeforeSessionReplacement() => CheckImportValidation();
    [Fact] public Task AssetPreparationIsTransactional() => CheckAssetPreparation();
    [Fact] public Task PageScopedAssetInventory() => CheckPageScopedAssets();
    [Fact] public Task DocumentRecoveryLifecycle() => CheckDocumentRecoveryLifecycle();
    [Fact] public Task FailedSavePreservesLiveSession() => CheckFailedSavePreservesSession();
    [Fact] public Task ConcurrentEditsRemainDirtyAfterSave() => CheckConcurrentEditDuringSave();
    [Fact] public Task LatestNavigationRequestWins() => CheckLatestNavigationWins();
    [Fact] public Task StructuralDeletionInvalidatesEditorPage() => CheckStructuralDeletionInvalidatesEditorPage();
    [Fact] public void OperationCancellationIsPreserved() => CheckCancellationPropagation();
    [Fact] public Task ExportUsesAnIsolatedSnapshot() => CheckExportSnapshotIsolation();
    [Fact] public void SnapshotsShareImmutableAssets() => CheckSnapshotAssetSharing();
    [Fact] public Task AssetsExposeStreamingContent() => CheckAssetStreamingContent();
    [Fact] public void PluginAssetReferencesAreExplicit() => CheckExplicitPluginAssetReferences();
    [Fact] public void DiagnosticLogsAreStructuredAndRedacted() => CheckDiagnosticLogging();
    [Fact] public void CommonMarkImportAndExportLimitations() => CheckMarkdownInterchange();
    [Fact] public void AtomicExportWithSidecarArtifacts() => CheckAtomicSidecarExport();
    [Fact] public void MalformedSidecarArtifactsDoNotReplaceDocument() => CheckMalformedSidecarExport();
    [Fact] public void PdfExportUsesBundledFonts() => CheckPortablePdfExport();
}
