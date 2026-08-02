using System.Text.Json.Nodes;

namespace MERD.Extensibility.Contracts;

/// <summary>
/// Stable host operations available to editor plug-ins without exposing the main window view model.
/// </summary>
public interface IMerdEditorHost
{
    bool IsPageSelected { get; }
    void InsertContent(
        JsonObject node,
        JsonObject? assets = null,
        MerdEditorInsertionPlacement placement = MerdEditorInsertionPlacement.Selection);
    void ExecuteEditorCommand(string command, object? argument = null);
}

public enum MerdEditorInsertionPlacement
{
    Selection,
    TopLevelAfterSelection
}
