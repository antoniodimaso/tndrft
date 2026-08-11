using MERD.Application.Results;
using MERD.Application.Services;
using MERD.Domain.Assets;
using MERD.Domain.Validation;

namespace MERD.Avalonia.PluginAdapters.Lectern;

internal sealed record PreparedLecternPdf(
    LecternViewState Candidate,
    ProjectAsset Asset,
    Guid? PreviousAssetId);

/// <summary>Owns Lectern document state and PDF asset transactions, independently of the view.</summary>
internal sealed class LecternDocumentController : IDisposable
{
    private readonly DocumentSession _session;
    private readonly AssetService _assets;
    private Guid _documentId;
    private bool _disposed;

    public LecternDocumentController(DocumentSession session, AssetService assets)
    {
        _session = session;
        _assets = assets;
        _documentId = session.Snapshot.DocumentId;
        State = LecternDocumentStateStore.Read(session.Snapshot.Project.Document);
        session.StateChanged += OnSessionStateChanged;
    }

    public LecternViewState State { get; private set; }
    public event EventHandler<LecternViewState>? DocumentChanged;

    public async Task<PreparedLecternPdf> PreparePdfAsync(
        string path,
        CancellationToken cancellationToken = default)
    {
        var prepared = await _assets.PrepareFileAsync(path, cancellationToken).ConfigureAwait(false);
        if (prepared.Data.Length <= 0 || prepared.Data.Length > DomainRules.MaxAssetBytes)
            throw new InvalidDataException("Lectern supports PDF files between 1 byte and 100 MiB.");
        return new PreparedLecternPdf(
            new LecternViewState
            {
                PdfAssetId = prepared.Id,
                PdfFileName = prepared.FileName,
                PageNumber = 1,
                PageOffsetRatio = 0,
                ZoomPercent = 100,
                ExtensionData = State.ExtensionData
            },
            prepared,
            State.PdfAssetId);
    }

    public void Commit(PreparedLecternPdf selection)
    {
        var committed = _assets.CommitPrepared(selection.Asset);
        State.PdfAssetId = committed.Id;
        State.PdfFileName = selection.Candidate.PdfFileName;
        State.PageNumber = selection.Candidate.PageNumber;
        State.PageOffsetRatio = selection.Candidate.PageOffsetRatio;
        State.ZoomPercent = selection.Candidate.ZoomPercent;
        PersistState();
        if (selection.PreviousAssetId is { } previous && previous != committed.Id)
            _session.Execute(new RemoveUnreferencedAssetCommand(previous));
    }

    public ProjectAsset? FindAsset(Guid assetId) => _session.Snapshot.Project.FindAsset(assetId);

    public void PersistState()
    {
        var result = _session.Execute(LecternDocumentStateStore.CreateWriteCommand(State));
        if (!result.Succeeded)
            throw new InvalidDataException(result.Error ?? "Lectern state could not be persisted.");
    }

    private void OnSessionStateChanged(object? sender, EventArgs e)
    {
        var document = _session.Snapshot.Project.Document;
        if (document.Id == _documentId) return;
        _documentId = document.Id;
        State = LecternDocumentStateStore.Read(document);
        DocumentChanged?.Invoke(this, State);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _session.StateChanged -= OnSessionStateChanged;
        DocumentChanged = null;
    }
}
