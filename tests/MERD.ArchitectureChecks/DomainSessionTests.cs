using System.Runtime.CompilerServices;
using MERD.Domain;
using Xunit;

namespace MERD.ArchitectureChecks;

public sealed partial class ArchitectureComplianceTests
{
    [Fact] public void DomainNumericValidation() => CheckDomainNumericValidation();
    [Fact] public void DomainPublicApiCannotConstructOrMutateState() => CheckDomainConstructionBoundary();
    [Fact]
    public void DomainInternalsAreVisibleOnlyToTestAssemblies()
    {
        var friends = typeof(DocumentProject).Assembly
            .GetCustomAttributes(typeof(InternalsVisibleToAttribute), inherit: false)
            .Cast<InternalsVisibleToAttribute>()
            .Select(attribute => attribute.AssemblyName)
            .Order(StringComparer.Ordinal)
            .ToArray();

        Xunit.Assert.Equal(
            ["MERD.ArchitectureChecks", "MERD.PerformanceChecks"],
            friends);
    }
    [Fact] public void DocumentCommandsRefreshSessionIndex() => CheckDocumentCommandBoundary();

    [Fact] public void EquivalentEditorSnapshotDoesNotMarkDocumentDirty()
        => CheckEquivalentPageSnapshotDoesNotDirtySession();
    [Fact] public void FailedDocumentCommandsAreAtomic() => CheckFailedDocumentCommandRollback();
    [Fact] public void StaleDocumentCommandsAreRejected() => CheckDocumentRevisionConflict();
    [Fact] public void PageSelectionDoesNotChangeDocumentRevision() => CheckSelectionRevisionIndependence();
    [Fact] public void DocumentIndexTracksAndSharesRevisions() => CheckRevisionAwareDocumentIndex();
    [Fact] public void DocumentSnapshotIsDetachedAndReadOnly() => CheckDocumentSnapshotBoundary();
    [Fact] public void PluginIdentifiersAreFilesystemSafe() => CheckPluginIdentifierPolicy();
    [Fact] public void PluginQuarantineRoundTrips() => CheckPluginQuarantineRoundTrip();
}
