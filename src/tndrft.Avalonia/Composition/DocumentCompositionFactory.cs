using tndrft.Application.Abstractions;
using tndrft.Application.Services;
using tndrft.Extensibility.Registry;
using tndrft.Extensibility.Services;
using tndrft.Infrastructure.Platform;
using tndrft.Infrastructure.Storage;
using tndrft.Presentation.Abstractions;

namespace tndrft.Avalonia.Composition;

internal sealed record DocumentComposition(
    DocumentSession Session,
    DocumentOperationGate Operations,
    IProjectRepository Repository,
    DocumentRecoveryService Recovery,
    IProjectPackagePublisher PackagePublisher,
    DocumentService Documents,
    DocumentStructureService Structure,
    AssetService Assets);

internal static class DocumentCompositionFactory
{
    public static DocumentComposition Create(
        AppPaths paths,
        IErrorHandler errors,
        IClock clock,
        IApplicationDispatcher dispatcher,
        IReadOnlyPluginRegistry plugins)
    {
        var searchText = new PluginSearchTextProvider(plugins, errors);
        var workspace = new SqliteWorkspaceStore(paths, clock, searchText);
        var session = new DocumentSession(clock, workspace);
        var operations = new DocumentOperationGate();
        IProjectRepository repository = new PluginAwareProjectRepository(
            new ProjectPackageRepository(), plugins, errors);
        var publisher = new ProjectPackagePublisher(repository);
        publisher.StatusChanged += async (_, status) =>
        {
            try
            {
                await workspace.MarkPackageStatusAsync(
                    status.Status switch
                    {
                        PackagePublicationStatus.Updating => "publishing",
                        PackagePublicationStatus.Updated => "updated",
                        PackagePublicationStatus.Error => "error",
                        _ => "working-copy-saved"
                    },
                    status.Revision).ConfigureAwait(false);
            }
            catch (Exception exception) when (ExceptionPolicy.IsOperational(exception))
            {
                errors.Report(exception, "update workspace package status", notifyUser: false);
            }
        };
        var recovery = new DocumentRecoveryService(repository, paths, errors, clock);
        var documents = new DocumentService(
            session,
            repository,
            clock,
            errors,
            recovery,
            operations,
            dispatcher,
            publisher);
        var structure = new DocumentStructureService(session);
        var assets = new AssetService(session, new LocalAssetFileReader(), dispatcher);
        return new DocumentComposition(session, operations, repository, recovery, publisher, documents, structure, assets);
    }
}
