using tndrft.Application.Abstractions;
using tndrft.Avalonia;
using tndrft.Avalonia.Services;
using Xunit;

namespace tndrft.ArchitectureChecks;

public sealed class AppStartupTests
{
    private static readonly ProductIdentity Identity = new(
        "Test Product",
        "Test documents",
        "Test Core",
        "Test.Assembly");

    [Fact]
    public void BootstrapShowsExpectedThemeFailuresWithoutMaskingProgrammingErrors()
    {
        Assert.True(tndrft.Avalonia.App.CanShowStartupFailure(new ThemeContractException("contract")));
        Assert.True(tndrft.Avalonia.App.CanShowStartupFailure(new ThemeValidationException("validation")));
        Assert.True(tndrft.Avalonia.App.CanShowStartupFailure(new IOException("storage")));
        Assert.False(tndrft.Avalonia.App.CanShowStartupFailure(new InvalidOperationException("programming")));
    }

    [Fact]
    public void RecoverableStartupFailureIsReportedExactlyOnce()
    {
        var log = new RecordingDiagnosticLog();

        var message = tndrft.Avalonia.App.ReportStartupFailure(
            new ThemeContractException("contract"),
            log,
            Identity);

        Assert.Equal(1, log.WriteCount);
        Assert.Equal("initialize desktop application", log.Operation);
        Assert.Equal("Test Product could not start. See the diagnostic log.", message);
    }

    [Fact]
    public void OperationalDiagnosticFailureRemainsVisibleAtBootstrap()
    {
        var message = tndrft.Avalonia.App.ReportStartupFailure(
            new ThemeValidationException("validation"),
            new ThrowingDiagnosticLog(new UnauthorizedAccessException("denied")),
            Identity);

        Assert.Equal(
            "Test Product could not start. The diagnostic log could not be written.",
            message);
    }

    [Fact]
    public void ProgrammingFailureInDiagnosticWriterIsNotHidden()
    {
        Assert.Throws<InvalidOperationException>(() => tndrft.Avalonia.App.ReportStartupFailure(
            new ThemeContractException("contract"),
            new ThrowingDiagnosticLog(new InvalidOperationException("programming")),
            Identity));
    }

    [Fact]
    public void ProcessBoundaryReportsTheSameExceptionOnlyOnce()
    {
        var log = new RecordingDiagnosticLog();
        var reporter = new FatalExceptionReporter(log);
        var failure = new InvalidOperationException("failure");

        reporter.Write("desktop application terminated unexpectedly", failure);
        reporter.Write("unhandled application-domain exception", failure);

        Assert.Equal(1, log.WriteCount);
        Assert.Equal("desktop application terminated unexpectedly", log.Operation);
    }

    [Fact]
    public void ProcessBoundaryDoesNotConflateDistinctExceptions()
    {
        var log = new RecordingDiagnosticLog();
        var reporter = new FatalExceptionReporter(log);

        reporter.Write("first operation", new InvalidOperationException("same message"));
        reporter.Write("second operation", new InvalidOperationException("same message"));

        Assert.Equal(2, log.WriteCount);
        Assert.Equal("second operation", log.Operation);
    }

    private sealed class RecordingDiagnosticLog : IDiagnosticLog
    {
        public string LogsDirectory => "test-logs";
        public int WriteCount { get; private set; }
        public string? Operation { get; private set; }

        public void Write(Exception exception, string operation)
        {
            ArgumentNullException.ThrowIfNull(exception);
            WriteCount++;
            Operation = operation;
        }
    }

    private sealed class ThrowingDiagnosticLog(Exception failure) : IDiagnosticLog
    {
        public string LogsDirectory => "test-logs";

        public void Write(Exception exception, string operation)
            => throw failure;
    }
}
