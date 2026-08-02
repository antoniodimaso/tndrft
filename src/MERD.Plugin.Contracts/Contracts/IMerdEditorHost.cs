namespace MERD.Extensibility.Contracts;

/// <summary>
/// Stable host operations available to editor plug-ins without exposing the main window view model.
/// </summary>
public interface IMerdEditorHost
{
    bool IsPageSelected { get; }
    ValueTask InsertImageAsync(CancellationToken cancellationToken = default);
    ValueTask InsertMathAsync(CancellationToken cancellationToken = default);
    ValueTask InsertInlineMathAsync(CancellationToken cancellationToken = default);
    ValueTask InsertDefinitionAsync(CancellationToken cancellationToken = default);
    void InsertCanvas();
    void ExecuteEditorCommand(string command, object? argument = null);
}
