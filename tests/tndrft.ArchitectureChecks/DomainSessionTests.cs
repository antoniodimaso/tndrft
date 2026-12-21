using System.Runtime.CompilerServices;
using tndrft.Domain;
using Xunit;

namespace tndrft.ArchitectureChecks;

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
            ["tndrft.ArchitectureChecks", "tndrft.PerformanceChecks"],
            friends);
    }
    [Fact] public Task DocumentCommandsRefreshSessionIndex() => CheckDocumentCommandBoundary();

    [Fact] public Task EquivalentEditorSnapshotDoesNotMarkDocumentDirty()
        => CheckEquivalentPageSnapshotDoesNotDirtySession();
    [Fact] public Task FailedDocumentCommandsAreAtomic() => CheckFailedDocumentCommandRollback();
    [Fact] public Task StaleDocumentCommandsAreRejected() => CheckDocumentRevisionConflict();
    [Fact] public Task PageSelectionDoesNotChangeDocumentRevision() => CheckSelectionRevisionIndependence();
    [Fact] public Task DocumentIndexTracksAndSharesRevisions() => CheckRevisionAwareDocumentIndex();
    [Fact] public void DocumentSnapshotIsDetachedAndReadOnly() => CheckDocumentSnapshotBoundary();
    [Fact] public void PluginIdentifiersAreFilesystemSafe() => CheckPluginIdentifierPolicy();
    [Fact] public void PluginQuarantineRoundTrips() => CheckPluginQuarantineRoundTrip();
}
