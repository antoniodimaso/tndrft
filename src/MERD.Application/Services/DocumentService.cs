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
    IApplicationDispatcher? dispatcher = null,
    IProjectPackagePublisher? publisher = null)
{
    private readonly DocumentOperationGate _operations = operations ?? new DocumentOperationGate();
    private readonly IApplicationDispatcher _dispatcher = dispatcher ?? InlineApplicationDispatcher.Instance;

    public async Task<DocumentProject> NewAsync(
        string title = "Untitled document",
        CancellationToken cancellationToken = default)
    {
        var now = clock.UtcNow;
        var created = DocumentProject.CreateNew(title);
        var project = created.WithDocument(created.Document.WithTimestamps(now, now));
        await session.LoadDocumentAsync(project, null, false, cancellationToken).ConfigureAwait(false);
        return project;
    }

    public async Task<OperationResult<DocumentProject>> OpenAsync(string path, CancellationToken cancellationToken = default)
    {
        try
        {
            return await _operations.RunAsync(async token =>
            {
                var project = await session.TryRecoverWorkingCopyAsync(path, token).ConfigureAwait(false)
                    ?? await repository.LoadAsync(path, token).ConfigureAwait(false);
                var validationErrors = DomainRules.Validate(project);
                if (validationErrors.Count != 0)
                {
                    return OperationResult.Failure<DocumentProject>(string.Join(Environment.NewLine, validationErrors));
                }

                await _dispatcher.InvokeAsync(
                    () => session.LoadDocumentAsync(project, path, false, token),
                    token).ConfigureAwait(false);
                return OperationResult.Success(project);
            }, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (ExceptionPolicy.IsOperational(exception))
        {
            errors?.Report(exception, "open a MERD document", notifyUser: false);
            return OperationResult.Failure<DocumentProject>(
                exception is InvalidDataException ? exception.Message : "Could not open the document.");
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
                var saveState = await _dispatcher.InvokeAsync(async () =>
                {
                    var savedChangeVersion = session.ChangeVersion;
                    var snapshot = session.CreatePersistenceProjection();
                    snapshot = DocumentAssetReferences.RemoveUnreferenced(snapshot);
                    snapshot = snapshot.WithDocument(snapshot.Document.WithModifiedUtc(modifiedUtc));
                    await session.CommitWorkingCopyAsync(snapshot, token).ConfigureAwait(true);
                    return (SavedChangeVersion: savedChangeVersion, Snapshot: snapshot);
                }, token).ConfigureAwait(false);

                var validationErrors = DomainRules.Validate(saveState.Snapshot);
                if (validationErrors.Count != 0)
                {
                    return OperationResult.Failure(string.Join(Environment.NewLine, validationErrors));
                }

                if (publisher is not null)
                {
                    await SetPackageStatusAsync(PackagePublicationStatus.Updating, token).ConfigureAwait(false);
                    await _dispatcher.InvokeAsync(
                        () => session.MarkWorkingCopySaved(targetPath, modifiedUtc, saveState.SavedChangeVersion),
                        token).ConfigureAwait(false);
                    _ = ObservePublicationAsync(
                        publisher.PublishAsync(targetPath, saveState.Snapshot, saveState.SavedChangeVersion, CancellationToken.None),
                        targetPath,
                        modifiedUtc,
                        saveState.SavedChangeVersion,
                        saveState.Snapshot.Document.Id);
                    return OperationResult.Success();
                }

                await SetPackageStatusAsync(PackagePublicationStatus.Updating, token).ConfigureAwait(false);
                ProjectSaveResult saveResult;
                try
                {
                    saveResult = publisher is null
                        ? await repository.SaveAsync(targetPath, saveState.Snapshot, token).ConfigureAwait(false)
                        : await publisher.PublishAsync(targetPath, saveState.Snapshot, saveState.SavedChangeVersion, token).ConfigureAwait(false);
                }
                catch
                {
                    await SetPackageStatusAsync(PackagePublicationStatus.Error, token).ConfigureAwait(false);
                    throw;
                }
                await SetPackageStatusAsync(
                    session.ChangeVersion == saveState.SavedChangeVersion
                        ? PackagePublicationStatus.Updated
                        : PackagePublicationStatus.NotUpdated,
                    token).ConfigureAwait(false);
                await _dispatcher.InvokeAsync(
                    () => session.MarkSavedAsync(
                        targetPath, modifiedUtc, saveState.SavedChangeVersion, saveResult.Project, token),
                    token).ConfigureAwait(false);
                if (recovery is not null)
                {
                    try
                    {
                        await recovery.DeleteAsync(saveState.Snapshot.Document.Id, token).ConfigureAwait(false);
                    }
                    catch (Exception exception) when (ExceptionPolicy.IsOperational(exception))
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
        catch (Exception exception) when (ExceptionPolicy.IsOperational(exception))
        {
            errors?.Report(exception, "save a MERD document", notifyUser: false);
            return OperationResult.Failure("Could not save the document.");
        }
    }

    private Task SetPackageStatusAsync(
        PackagePublicationStatus status,
        CancellationToken cancellationToken)
        => _dispatcher.InvokeAsync(() => session.SetPackageStatus(status), cancellationToken);

    private async Task ObservePublicationAsync(
        Task<ProjectSaveResult> publication,
        string targetPath,
        DateTimeOffset modifiedUtc,
        long savedChangeVersion,
        Guid documentId)
    {
        try
        {
            var result = await publication.ConfigureAwait(false);
            var isCurrent = await _dispatcher.InvokeAsync(async () =>
            {
                var current = session.ChangeVersion == savedChangeVersion;
                session.SetPackageStatus(current ? PackagePublicationStatus.Updated : PackagePublicationStatus.NotUpdated);
                await session.MarkSavedAsync(targetPath, modifiedUtc, savedChangeVersion, result.Project).ConfigureAwait(true);
                return current;
            }).ConfigureAwait(false);
            if (isCurrent && recovery is not null)
            {
                try { await recovery.DeleteAsync(documentId).ConfigureAwait(false); }
                catch (Exception exception) when (ExceptionPolicy.IsOperational(exception))
                {
                    errors?.Report(exception, "delete a completed recovery snapshot", notifyUser: false);
                }
            }
        }
        catch (Exception exception) when (ExceptionPolicy.IsOperational(exception))
        {
            try
            {
                await _dispatcher.InvokeAsync(() => session.SetPackageStatus(PackagePublicationStatus.Error)).ConfigureAwait(false);
            }
            catch (Exception dispatchException) when (ExceptionPolicy.IsOperational(dispatchException))
            {
                errors?.Report(dispatchException, "update package publication status", notifyUser: false);
            }
            errors?.Report(exception, "publish a MERD document package", notifyUser: false);
        }
    }
}
