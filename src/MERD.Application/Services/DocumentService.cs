using MERD.Application.Abstractions;
using MERD.Application.Results;
using MERD.Domain;
using MERD.Domain.Validation;

namespace MERD.Application.Services;

public sealed class DocumentService(
    DocumentSession session,
    IProjectRepository repository,
    IClock clock)
{
    public MerdProject New(string title = "Documento senza titolo")
    {
        var project = MerdProject.CreateNew(title);
        project.Document.CreatedUtc = clock.UtcNow;
        project.Document.ModifiedUtc = clock.UtcNow;
        session.Replace(project, null, false);
        return project;
    }

    public async Task<OperationResult<MerdProject>> OpenAsync(string path, CancellationToken cancellationToken = default)
    {
        try
        {
            var project = await repository.LoadAsync(path, cancellationToken).ConfigureAwait(false);
            var validationErrors = DomainRules.Validate(project);
            if (validationErrors.Count != 0)
            {
                return OperationResult<MerdProject>.Failure(string.Join(Environment.NewLine, validationErrors));
            }

            session.Replace(project, path, false);
            return OperationResult<MerdProject>.Success(project);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException)
        {
            return OperationResult<MerdProject>.Failure(exception.Message);
        }
    }


    public async Task<OperationResult<MerdProject>> RecoverAsync(
        string autosavePath,
        string? originalPath,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var project = await repository.LoadAsync(autosavePath, cancellationToken).ConfigureAwait(false);
            var validationErrors = DomainRules.Validate(project);
            if (validationErrors.Count != 0)
            {
                return OperationResult<MerdProject>.Failure(string.Join(Environment.NewLine, validationErrors));
            }

            session.Replace(project, originalPath, true);
            return OperationResult<MerdProject>.Success(project);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException)
        {
            return OperationResult<MerdProject>.Failure(exception.Message);
        }
    }

    public async Task<OperationResult> SaveAsync(string? path = null, CancellationToken cancellationToken = default)
    {
        var targetPath = path ?? session.CurrentPath;
        if (string.IsNullOrWhiteSpace(targetPath))
        {
            return OperationResult.Failure("Nessun percorso di salvataggio selezionato.");
        }

        var validationErrors = DomainRules.Validate(session.Project);
        if (validationErrors.Count != 0)
        {
            return OperationResult.Failure(string.Join(Environment.NewLine, validationErrors));
        }

        try
        {
            session.Project.Document.ModifiedUtc = clock.UtcNow;
            await repository.SaveAsync(targetPath, session.Project, cancellationToken).ConfigureAwait(false);
            session.MarkSaved(targetPath);
            return OperationResult.Success();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return OperationResult.Failure(exception.Message);
        }
    }
}
