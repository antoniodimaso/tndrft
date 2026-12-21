using tndrft.Plugin.Lectern;
using Xunit;

namespace tndrft.ArchitectureChecks;

public sealed class LecternCleanupTests
{
    [Fact]
    public void SetupFailureIsRethrownWhenCleanupSucceeds()
    {
        var operationFailure = new InvalidDataException("open");

        var thrown = Assert.Throws<InvalidDataException>(() =>
            TemporaryArtifactCleanup.RunAfterSetupFailure(operationFailure, () => { }));

        Assert.Same(operationFailure, thrown);
    }

    [Fact]
    public void SetupAndOperationalCleanupFailuresAreAggregated()
    {
        var operationFailure = new InvalidDataException("open");
        var cleanupFailure = new IOException("delete");

        var thrown = Assert.Throws<AggregateException>(() =>
            TemporaryArtifactCleanup.RunAfterSetupFailure(
                operationFailure,
                () => throw cleanupFailure));

        Assert.Equal([operationFailure, cleanupFailure], thrown.InnerExceptions);
    }

    [Fact]
    public void NonOperationalCleanupFailurePropagates()
    {
        var cleanupFailure = new InvalidOperationException("programming defect");

        var thrown = Assert.Throws<InvalidOperationException>(() =>
            TemporaryArtifactCleanup.RunAfterSetupFailure(
                new InvalidDataException("open"),
                () => throw cleanupFailure));

        Assert.Same(cleanupFailure, thrown);
    }

    [Fact]
    public void DisposeReportsOneOperationalCleanupFailure()
    {
        var cleanupFailure = new UnauthorizedAccessException("delete");
        var reported = new List<Exception>();

        TemporaryArtifactCleanup.RunDuringDispose(
            () => throw cleanupFailure,
            reported.Add);

        Assert.Equal([cleanupFailure], reported);
    }

    [Fact]
    public void DisposePropagatesNonOperationalCleanupFailure()
    {
        var cleanupFailure = new InvalidOperationException("programming defect");
        var reports = 0;

        var thrown = Assert.Throws<InvalidOperationException>(() =>
            TemporaryArtifactCleanup.RunDuringDispose(
                () => throw cleanupFailure,
                _ => reports++));

        Assert.Same(cleanupFailure, thrown);
        Assert.Equal(0, reports);
    }
}
