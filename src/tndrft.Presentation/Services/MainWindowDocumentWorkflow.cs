using tndrft.Application.Abstractions;
using tndrft.Application.Services;
using tndrft.Extensibility.Contracts;
using tndrft.Presentation.Abstractions;

namespace tndrft.Presentation.Services;

public sealed class MainWindowDocumentWorkflow(
    DocumentSession session,
    DocumentService documents,
    ImportExportCoordinator conversion,
    IFileDialogService files,
    IMessageService messages,
    IDocumentStateCoordinator stateCoordinator,
    DocumentClosePipeline closePipeline,
    IWorkspaceNavigator navigator,
    IFileDropRouter fileDrops)
{
    public bool IsBusy { get; private set; }
    public string StatusText { get; private set; } = "Ready";
    public event EventHandler? VisualStateChanged;

    public Task InitializeAsync()
        => navigator.NavigateAsync(session.CurrentPageNodeId ?? session.Snapshot.FindFirstPage()?.Id);

    public Task<bool> ConfirmPendingChangesAsync()
        => closePipeline.PrepareAsync(_ => SaveCoreAsync(flushEditor: false));

    public async Task HandleDroppedFileAsync(string path)
    {
        var extension = Path.GetExtension(path).ToLowerInvariant();
        if (extension == DocumentFileFormat.Extension)
        {
            if (await ConfirmPendingChangesAsync().ConfigureAwait(true))
                await OpenPathAsync(path).ConfigureAwait(true);
        }
        else if (conversion.ImportExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase))
        {
            if (await ConfirmPendingChangesAsync().ConfigureAwait(true))
                await ImportPathAsync(path).ConfigureAwait(true);
        }
        else if (!await fileDrops.HandleAsync(path).ConfigureAwait(true))
        {
            await messages.ShowInfoAsync($"Unsupported format: {extension}.").ConfigureAwait(true);
        }
    }

    public async Task NewAsync()
    {
        if (!await ConfirmPendingChangesAsync().ConfigureAwait(true)) return;
        await documents.NewAsync().ConfigureAwait(true);
        await navigator.NavigateAsync(session.CurrentPageNodeId ?? session.Snapshot.FindFirstPage()?.Id)
            .ConfigureAwait(true);
        SetStatus("New document");
    }

    public async Task OpenAsync()
    {
        var path = await files.OpenProjectAsync().ConfigureAwait(true);
        if (path is null || !await ConfirmPendingChangesAsync().ConfigureAwait(true)) return;
        await OpenPathAsync(path).ConfigureAwait(true);
    }

    public Task<bool> SaveAsync() => SaveCoreAsync(flushEditor: true);

    private async Task<bool> SaveCoreAsync(bool flushEditor)
    {
        if (flushEditor) await stateCoordinator.FlushAsync().ConfigureAwait(true);
        var path = session.CurrentPath
                   ?? await files.SaveProjectAsync(SafeFileName(session.Snapshot.Title) + DocumentFileFormat.Extension)
                       .ConfigureAwait(true);
        if (path is null) return false;
        SetBusy(true);
        try
        {
            var result = await documents.SaveAsync(path).ConfigureAwait(true);
            if (!result.Succeeded)
            {
                await messages.ShowErrorAsync(result.Error ?? "Could not save the document.").ConfigureAwait(true);
                return false;
            }
            SetStatus("Document saved");
            return true;
        }
        finally { SetBusy(false); }
    }

    public async Task SaveAsAsync()
    {
        var path = await files.SaveProjectAsync(SafeFileName(session.Snapshot.Title) + DocumentFileFormat.Extension)
            .ConfigureAwait(true);
        if (path is null) return;
        await stateCoordinator.FlushAsync().ConfigureAwait(true);
        SetBusy(true);
        try
        {
            var result = await documents.SaveAsync(path).ConfigureAwait(true);
            if (!result.Succeeded)
                await messages.ShowErrorAsync(result.Error ?? "Could not save the document.").ConfigureAwait(true);
            else
                SetStatus("Document saved");
        }
        finally { SetBusy(false); }
    }

    public async Task ImportAsync()
    {
        var extensions = conversion.ImportExtensions;
        if (extensions.Count == 0)
        {
            await messages.ShowInfoAsync("No importer is available.").ConfigureAwait(true);
            return;
        }
        var path = await files.OpenFileAsync(
            "Import document", [new FileDialogFilter("Supported documents", extensions)]).ConfigureAwait(true);
        if (path is null || !await ConfirmPendingChangesAsync().ConfigureAwait(true)) return;
        await ImportPathAsync(path).ConfigureAwait(true);
    }

    private async Task OpenPathAsync(string path)
    {
        SetBusy(true);
        try
        {
            var result = await documents.OpenAsync(path).ConfigureAwait(true);
            if (!result.Succeeded)
            {
                await messages.ShowErrorAsync(result.Error ?? "Could not open the document.").ConfigureAwait(true);
                return;
            }
            await navigator.NavigateAsync(session.CurrentPageNodeId ?? session.Snapshot.FindFirstPage()?.Id)
                .ConfigureAwait(true);
            SetStatus("Document opened");
        }
        finally { SetBusy(false); }
    }

    private async Task ImportPathAsync(string path)
    {
        SetBusy(true);
        try
        {
            var result = await conversion.ImportAsync(path).ConfigureAwait(true);
            if (!result.Succeeded)
            {
                await messages.ShowErrorAsync(result.Error ?? "Could not import the document.").ConfigureAwait(true);
                return;
            }
            await navigator.NavigateAsync(session.CurrentPageNodeId ?? session.Snapshot.FindFirstPage()?.Id)
                .ConfigureAwait(true);
            SetStatus($"Imported — save as {DocumentFileFormat.Extension}");
        }
        finally { SetBusy(false); }
    }

    private void SetBusy(bool value)
    {
        if (IsBusy == value) return;
        IsBusy = value;
        VisualStateChanged?.Invoke(this, EventArgs.Empty);
    }

    private void SetStatus(string value)
    {
        if (StatusText == value) return;
        StatusText = value;
        VisualStateChanged?.Invoke(this, EventArgs.Empty);
    }

    private static string SafeFileName(string value)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var safe = new string(value.Select(character => invalid.Contains(character) ? '_' : character).ToArray()).Trim();
        return string.IsNullOrWhiteSpace(safe) ? "document" : safe;
    }
}
