using Avalonia.Controls;
using Avalonia.Interactivity;
using MERD.Application.Services;
using MERD.Extensibility.Contracts;

namespace MERD.Avalonia.PluginAdapters.Lectern;

/// <summary>Owns Lectern chrome state, zoom selection, and presentation-only updates.</summary>
internal sealed class LecternPresentationCoordinator(
    TextBlock pdfNameText,
    TextBlock pageStatusText,
    ComboBox zoomBox,
    Func<LecternViewState> currentState,
    Action persistState,
    Func<bool> isReady,
    Func<Guid?> loadedAssetId,
    Func<string, Task> invokeScript,
    UiTaskRunner tasks)
{
    public static readonly int[] ZoomLevels = [25, 50, 75, 85, 100, 125, 150, 175, 200];
    private bool _syncingZoom;

    public void UpdateChrome(LecternViewState state, int pageCount)
    {
        pdfNameText.Text = string.IsNullOrWhiteSpace(state.PdfFileName) ? "No PDF open" : state.PdfFileName;
        SetZoomSelection(state.ZoomPercent);
        UpdatePageStatus(state.PageNumber, pageCount);
    }

    public void UpdatePageStatus(int pageNumber, int pageCount)
        => pageStatusText.Text = pageCount > 0 ? $"Page {Math.Clamp(pageNumber, 1, pageCount)} / {pageCount}" : string.Empty;

    public void SetLoadingStatus()
        => pageStatusText.Text = "Loading...";

    public void SetPdfErrorStatus()
        => pageStatusText.Text = "PDF error";

    public void HandleZoomSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_syncingZoom || zoomBox.SelectedItem is not int zoom) return;

        var state = currentState();
        if (Math.Abs(state.ZoomPercent - zoom) > 0.1)
        {
            state.ZoomPercent = zoom;
            persistState();
        }
        if (isReady() && loadedAssetId() is not null)
        {
            tasks.Run(invokeScript($"window.lecternHost && window.lecternHost.setZoom({zoom});"), "change Lectern zoom");
        }
    }

    public void SetZoomSelection(double zoom)
    {
        _syncingZoom = true;
        try
        {
            zoomBox.SelectedItem = (int)ClosestZoom(zoom);
        }
        finally
        {
            _syncingZoom = false;
        }
    }

    public static double ClosestZoom(double value)
        => ZoomLevels.MinBy(level => Math.Abs(level - (double.IsFinite(value) ? value : 100)));
}
