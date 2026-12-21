using System.Text.Json.Nodes;
using tndrft.Extensibility.Contracts;
using tndrft.Presentation.Abstractions;

namespace tndrft.Avalonia.Editor;

internal sealed record EditorPendingInsertion(
    JsonObject Node,
    JsonObject? Assets,
    EditorInsertionPlacement Placement,
    int Generation);
