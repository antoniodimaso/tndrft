using System.Text.Json.Nodes;

namespace MERD.Extensibility.Contracts;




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
