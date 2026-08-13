using MERD.Application.Abstractions;
using MERD.Application.Services;
using MERD.Extensibility.Registry;
using MERD.Extensibility.Services;
using MERD.Infrastructure.Platform;
using MERD.Infrastructure.Storage;
using MERD.Presentation.Abstractions;

namespace MERD.Avalonia.Composition;

internal sealed record DocumentComposition(
    DocumentSession Session,
    DocumentOperationGate Operations,
    IProjectRepository Repository,
    DocumentRecoveryService Recovery,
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
        IReadOnlyMerdPluginRegistry plugins)
    {
        var session = new DocumentSession(clock);
        var operations = new DocumentOperationGate();
        IProjectRepository repository = new PluginAwareProjectRepository(
            new MerdPackageRepository(clock), plugins, errors);
        var recovery = new DocumentRecoveryService(repository, paths, errors, clock);
        var documents = new DocumentService(
            session,
            repository,
            clock,
            errors,
            recovery,
            operations,
            dispatcher);
        var structure = new DocumentStructureService(session);
        var assets = new AssetService(session, new LocalAssetFileReader(), dispatcher);
        return new DocumentComposition(session, operations, repository, recovery, documents, structure, assets);
    }
}
