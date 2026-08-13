using System.Text.Json.Nodes;
using MERD.Extensibility.Contracts;
using MERD.Presentation.Abstractions;

namespace MERD.Avalonia.Editor;

internal sealed record EditorPendingInsertion(
    JsonObject Node,
    JsonObject? Assets,
    MerdEditorInsertionPlacement Placement,
    int Generation);
