using System.Text.Json.Nodes;

namespace tndrft.Extensibility.Contracts;

public interface IEditorHost
{
    bool IsPageSelected { get; }
    void InsertContent(
        JsonObject node,
        JsonObject? assets = null,
        EditorInsertionPlacement placement = EditorInsertionPlacement.Selection);
    void ExecuteEditorCommand(string command, object? argument = null);
}

public enum EditorInsertionPlacement
{
    Selection,
    TopLevelAfterSelection
}
