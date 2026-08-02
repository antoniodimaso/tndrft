using Avalonia.Controls;

namespace MERD.UI.Contracts;

public interface IToolPanelHeaderActionProvider
{
    Control CreateHeaderAction();
}

public interface IToolPanelReparentingAware
{
    IDisposable BeginReparenting();
}

public interface IToolPanelVisibilityAware
{
    void OnPanelHiding();
    void OnPanelShown();
}
