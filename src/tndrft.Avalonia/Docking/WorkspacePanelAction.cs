namespace tndrft.Avalonia.Docking;

/// <summary>
/// Host-neutral description of an action rendered by a panel's chrome.
/// Plugins reach this surface through their command and panel-action contracts;
/// the workspace never needs to know which plugin supplied the action.
/// </summary>
public sealed record WorkspacePanelActionDescriptor(
    string Id,
    string Label,
    string CommandId,
    int Order = 0,
    bool BeginGroup = false,
    Func<bool>? CanExecute = null,
    Func<ValueTask>? ExecuteAsync = null);
