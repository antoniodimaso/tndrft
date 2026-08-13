using MERD.Application.Abstractions;
using MERD.Application.Results;
using MERD.Domain;
using MERD.Domain.Documents;
using MERD.Domain.Validation;

namespace MERD.Application.Services;

public sealed class DocumentService(
    DocumentSession session,
    IProjectRepository repository,
    IClock clock,
    IErrorHandler? errors = null,
    IDocumentRecoveryService? recovery = null,
    DocumentOperationGate? operations = null,
    IApplicationDispatcher? dispatcher = null)
{
    private readonly DocumentOperationGate _operations = operations ?? new DocumentOperationGate();
    private readonly IApplicationDispatcher _dispatcher = dispatcher ?? InlineApplicationDispatcher.Instance;

    public MerdProject New(string title = "Untitled document")
    {
        var now = clock.UtcNow;
        var created = MerdProject.CreateNew(title);
        var project = created with { Document = created.Document with { CreatedUtc = now, ModifiedUtc = now } };
        session.LoadDocument(project, null, false);
        return project;
    }

    public async Task<OperationResult<MerdProject>> OpenAsync(string path, CancellationToken cancellationToken = default)
    {
        try
        {
            return await _operations.RunAsync(async token =>
            {
                var project = await repository.LoadAsync(path, token).ConfigureAwait(false);
                var validationErrors = DomainRules.Validate(project);
                if (validationErrors.Count != 0)
                {
                    return OperationResult.Failure<MerdProject>(string.Join(Environment.NewLine, validationErrors));
                }

                await _dispatcher.InvokeAsync(
                    () => session.LoadDocument(project, path, false),
                    token).ConfigureAwait(false);
                return OperationResult.Success(project);
            }, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (ExceptionPolicy.IsRecoverable(exception))
        {
            errors?.Report(exception, "open a MERD document", notifyUser: false);
            return OperationResult.Failure<MerdProject>("Could not open the document.");
        }
    }

    public async Task<OperationResult> SaveAsync(string? path = null, CancellationToken cancellationToken = default)
    {
        var targetPath = path ?? session.CurrentPath;
        if (string.IsNullOrWhiteSpace(targetPath))
        {
            return OperationResult.Failure("No save path has been selected.");
        }

        try
        {
            return await _operations.RunAsync(async token =>
            {
                var modifiedUtc = clock.UtcNow;
                var saveState = await _dispatcher.InvokeAsync(() =>
                {
                    var savedChangeVersion = session.ChangeVersion;
                    var documentSnapshot = session.Snapshot;
                    var snapshot = session.CreatePersistenceProjection(documentSnapshot.MaterializeForPersistence());
                    snapshot = DocumentAssetReferences.RemoveUnreferenced(snapshot);
                    snapshot = snapshot with { Document = snapshot.Document with { ModifiedUtc = modifiedUtc } };
                    return (SavedChangeVersion: savedChangeVersion, Snapshot: snapshot);
                }, token).ConfigureAwait(false);

                var validationErrors = DomainRules.Validate(saveState.Snapshot);
                if (validationErrors.Count != 0)
                {
                    return OperationResult.Failure(string.Join(Environment.NewLine, validationErrors));
                }

                await repository.SaveAsync(targetPath, saveState.Snapshot, token).ConfigureAwait(false);
                await _dispatcher.InvokeAsync(
                    () => session.MarkSaved(targetPath, modifiedUtc, saveState.SavedChangeVersion),
                    token).ConfigureAwait(false);
                if (recovery is not null)
                {
                    try
                    {
                        await recovery.DeleteAsync(saveState.Snapshot.Document.Id, token).ConfigureAwait(false);
                    }
                    catch (Exception exception) when (ExceptionPolicy.IsRecoverable(exception))
                    {
                        errors?.Report(exception, "delete a completed recovery snapshot", notifyUser: false);
                    }
                }
                return OperationResult.Success();
            }, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (ExceptionPolicy.IsRecoverable(exception))
        {
            errors?.Report(exception, "save a MERD document", notifyUser: false);
            return OperationResult.Failure("Could not save the document.");
        }
    }
}
