using tndrft.Infrastructure.Storage;
using System.Text.Json.Nodes;
using tndrft.Application.Abstractions;
using tndrft.Application.Results;
using tndrft.Application.Services;
using tndrft.Avalonia.Composition;
using tndrft.Avalonia.Services;
using tndrft.Domain;
using tndrft.Domain.Blocks;
using tndrft.Domain.Documents;
using tndrft.Domain.Styling;
using tndrft.Extensibility.Contracts;
using tndrft.Extensibility.Contributions;
using tndrft.Extensibility.Registry;
using tndrft.ImportExport.Contracts;
using tndrft.ImportExport.Markdown;
using tndrft.Infrastructure.Platform;
using tndrft.Kernel;
using tndrft.Presentation.Abstractions;
using tndrft.Presentation.Services;
using tndrft.Presentation.ViewModels;
using tndrft.UI.Contracts;
using Xunit;

namespace tndrft.ArchitectureChecks;

public sealed class PresentationWorkflowTests
{
    [Fact]
    public async Task ViewModelProjectsEditorStateAndStopsListeningAfterDispose()
    {
        var fixture = new PresentationFixture();
        using var viewModel = fixture.CreateViewModel();

        fixture.Editor.RaiseStatus(new EditorStatusChangedEventArgs(
            12, 80, 1.25, true, true, true, true, true, true,
            ParagraphRole.Heading2, "center", "Inter", 16, "#112233", "#ffeeaa"));
        Assert.Equal(12, viewModel.WordCount);
        Assert.Equal(125, viewModel.ZoomPercent);
        Assert.Equal(ParagraphRole.Heading2, viewModel.SelectedParagraphRole);
        Assert.True(viewModel.IsBold);
        Assert.True(viewModel.IsItalic);
        Assert.True(viewModel.IsUnderline);
        Assert.True(viewModel.IsStrike);

        viewModel.SetZoom(118);
        viewModel.SetFontFamily("Cambria");
        viewModel.SetFontSize(18);
        viewModel.SetParagraphRole(ParagraphRole.Title);
        viewModel.SetTextColor("#010203");
        viewModel.SetHighlight("#ffffff");
        viewModel.SetHighlight(null);
        System.Windows.Input.ICommand editorAction = viewModel.EditorActionCommand;
        Assert.True(editorAction.CanExecute(EditorAction.ToggleBold));
        editorAction.Execute(EditorAction.ToggleBold);
        Assert.Equal(1.25, fixture.Editor.Zoom);
        Assert.Equal<EditorCommand>(
        [
            new EditorCommand.SetFontFamily("Cambria"),
            new EditorCommand.SetFontSize(18),
            new EditorCommand.SetParagraphRole(ParagraphRole.Title),
            new EditorCommand.SetTextColor("#010203"),
            new EditorCommand.SetHighlight("#ffffff"),
            new EditorCommand.SetHighlight(null),
            new EditorCommand.Perform(EditorAction.ToggleBold)
        ], fixture.Editor.Commands);

        fixture.Navigator.Raise(new WorkspaceNavigationChangedEventArgs(Guid.NewGuid(), "Chapter", false));
        Assert.Equal(0, viewModel.WordCount);
        Assert.Equal("Chapter — chapter", viewModel.StatusText);
        fixture.Navigator.Raise(new WorkspaceNavigationChangedEventArgs(Guid.NewGuid(), "Page", true));
        Assert.Equal("Page", viewModel.StatusText);
        foreach (var option in viewModel.ParagraphRoles)
        {
            fixture.Editor.RaiseStatus(new EditorStatusChangedEventArgs(1, 1, 1,
                paragraphRole: option.Role, fontFamily: "", fontSize: 0, foreground: "", highlight: ""));
            Assert.Equal(option.Role, viewModel.SelectedParagraphRole);
        }
        editorAction.Execute(null);
        Assert.Equal(7, fixture.Editor.Commands.Count);
        ((IEditorHost)viewModel).ExecuteEditorCommand("example.custom", "argument");
        Assert.Equal(("example.custom", "argument"), Assert.Single(fixture.Editor.PluginCommands));
        fixture.Navigator.Raise(new WorkspaceNavigationChangedEventArgs(null, null, false));
        Assert.Equal("No page", viewModel.StatusText);

        viewModel.Dispose();
        fixture.Editor.RaiseStatus(new EditorStatusChangedEventArgs(99, 99, 1));
        Assert.Equal(0, viewModel.WordCount);
    }

    [Fact]
    public void ViewModelClearsMixedFormattingAndProjectsAlignmentAndLists()
    {
        var fixture = new PresentationFixture();
        using var viewModel = fixture.CreateViewModel();

        fixture.Editor.RaiseStatus(new EditorStatusChangedEventArgs(
            2, 12, 1,
            bold: null,
            italic: null,
            underline: false,
            strike: false,
            paragraphRole: null,
            alignment: null,
            fontFamily: null,
            fontSize: null,
            foreground: null,
            highlight: null,
            bulletList: null,
            orderedList: false));

        Assert.Null(viewModel.IsBold);
        Assert.Null(viewModel.IsItalic);
        Assert.Null(viewModel.SelectedParagraphRole);
        Assert.Null(viewModel.SelectedFontFamily);
        Assert.Null(viewModel.SelectedFontSize);
        Assert.Null(viewModel.IsAlignLeft);
        Assert.Null(viewModel.IsAlignCenter);
        Assert.Null(viewModel.IsAlignRight);
        Assert.Null(viewModel.IsBulletList);
        Assert.False(viewModel.IsOrderedList);

        fixture.Editor.RaiseStatus(new EditorStatusChangedEventArgs(
            2, 12, 1,
            paragraphRole: ParagraphRole.Normal,
            alignment: "center",
            fontFamily: "Segoe UI",
            fontSize: 11,
            foreground: "#202020",
            bulletList: true,
            orderedList: false));

        Assert.False(viewModel.IsAlignLeft);
        Assert.True(viewModel.IsAlignCenter);
        Assert.False(viewModel.IsAlignRight);
        Assert.True(viewModel.IsBulletList);
        Assert.False(viewModel.IsOrderedList);
    }

    [Fact]
    public void EditorBindingCommitsSnapshotsForwardsEventsAndUnsubscribes()
    {
        var fixture = new PresentationFixture();
        using var binding = fixture.Binding;
        var statuses = 0;
        var navigations = 0;
        binding.StatusChanged += (_, _) => statuses++;
        binding.NavigationChanged += (_, _) => navigations++;

        fixture.Editor.RaiseContentChanged();
        Assert.True(fixture.Session.IsDirty);
        var current = fixture.Session.Snapshot.FindFirstPage()!;
        var changed = current.Page!.WithBlocks([ParagraphBlock.FromText("committed")]);
        fixture.Editor.RaiseSnapshot(new EditorPageSnapshotEventArgs(current.Page.Id, changed));
        fixture.Editor.RaiseStatus(new EditorStatusChangedEventArgs(1, 9, 1));
        fixture.Navigator.Raise(new WorkspaceNavigationChangedEventArgs(current.Id, current.Title, true));

        Assert.Equal("committed", Assert.IsType<ParagraphBlock>(
            fixture.Session.Snapshot.FindFirstPage()!.Page!.Blocks[0]).PlainText);
        Assert.Equal(1, statuses);
        Assert.Equal(1, navigations);

        binding.ExecuteCommand(new EditorCommand.Perform(EditorAction.ToggleBold));
        binding.SetZoom(1.5);
        binding.InsertContent(new JsonObject { ["type"] = "paragraph" }, null,
            EditorInsertionPlacement.TopLevelAfterSelection);
        Assert.Equal(1.5, fixture.Editor.Zoom);
        Assert.Single(fixture.Editor.Insertions);

        binding.Dispose();
        fixture.Editor.RaiseStatus(new EditorStatusChangedEventArgs(2, 10, 1));
        Assert.Equal(1, statuses);
    }

    [Fact]
    public async Task DocumentWorkflowCoversNewOpenSaveImportAndDropRouting()
    {
        var fixture = new PresentationFixture();
        var workflow = fixture.Workflow;
        var visualChanges = 0;
        workflow.VisualStateChanged += (_, _) => visualChanges++;

        await workflow.InitializeAsync();
        await workflow.NewAsync();
        Assert.Equal("New document", workflow.StatusText);

        fixture.Files.SaveProjectResult = "saved.tndrft";
        Assert.True(await workflow.SaveAsync());
        Assert.Equal("saved.tndrft", fixture.Session.CurrentPath);
        await workflow.SaveAsAsync();
        Assert.True(fixture.State.FlushCount >= 2);

        fixture.Files.OpenProjectResult = "opened.tndrft";
        fixture.Repository.Loaded = DocumentProject.CreateNew("Opened");
        await workflow.OpenAsync();
        Assert.Equal("Document opened", workflow.StatusText);

        fixture.Files.OpenFileResult = "import.md";
        await workflow.ImportAsync();
        Assert.Equal("Imported — save as .tndrft", workflow.StatusText);

        await workflow.HandleDroppedFileAsync("unknown.xyz");
        Assert.Contains(fixture.Messages.Info, value => value.Contains("Unsupported format", StringComparison.Ordinal));
        fixture.FileDrops.Handled = true;
        await workflow.HandleDroppedFileAsync("handled.xyz");
        Assert.True(visualChanges > 0);
    }

    [Fact]
    public async Task WorkflowSurfacesCancelledDialogsAndOperationalFailures()
    {
        var fixture = new PresentationFixture();
        Assert.False(await fixture.Workflow.SaveAsync());
        await fixture.Workflow.SaveAsAsync();
        await fixture.Workflow.OpenAsync();

        var emptyConversion = new ImportExportCoordinator(
            [], [], fixture.Session, new AtomicDocumentExportPublisher());
        var emptyWorkflow = new MainWindowDocumentWorkflow(
            fixture.Session, fixture.Documents, emptyConversion, fixture.Files, fixture.Messages,
            fixture.State, new DocumentClosePipeline(fixture.Session, fixture.State, fixture.Messages, fixture.Recovery),
            fixture.Navigator, fixture.FileDrops);
        await emptyWorkflow.ImportAsync();
        Assert.Contains("No importer is available.", fixture.Messages.Info);

        await fixture.Session.LoadDocumentAsync(DocumentProject.CreateNew("failure"), "existing.tndrft", false);
        fixture.Repository.ThrowOnSave = true;
        Assert.False(await fixture.Workflow.SaveAsync());
        fixture.Repository.ThrowOnSave = false;
        fixture.Repository.ThrowOnLoad = true;
        fixture.Files.OpenProjectResult = "broken.tndrft";
        await fixture.Workflow.OpenAsync();
        Assert.True(fixture.Messages.Errors.Count >= 2);
    }

    [Fact]
    public async Task DesktopExportWritesTheRevisionReviewedBeforeConfirmation()
    {
        using var session = new DocumentSession();
        var page = session.Snapshot.FindFirstPage()!.Page!;
        var original = page.WithBlocks([ParagraphBlock.FromText("Reviewed content")]);
        Assert.True((await session.ExecuteAsync(new ReplacePageContentCommand(page.Id, original))).Succeeded);
        var reviewedRevision = session.Snapshot.Revision;

        var folder = Directory.CreateTempSubdirectory("tndrft-export-");
        try
        {
            var path = Path.Combine(folder.FullName, "document.md");
            var exporter = new MarkdownExporter();
            var contribution = new HostExporterContribution("markdown", "Markdown", ".md", () => exporter);
            var files = new Dialogs { SaveFileResult = path };
            var messages = new RecordingMessages
            {
                Confirm = async warning =>
                {
                    Assert.Contains("Page layout and pagination are not preserved.", warning, StringComparison.Ordinal);
                    Assert.Equal(reviewedRevision, session.Snapshot.Revision);
                    Assert.False(File.Exists(path));
                    var edited = page.WithBlocks([ParagraphBlock.FromText("Edited during confirmation")]);
                    Assert.True((await session.ExecuteAsync(new ReplacePageContentCommand(page.Id, edited))).Succeeded);
                    return true;
                }
            };
            using var operations = new DocumentOperationGate();
            var conversion = new ImportExportCoordinator(
                [], [exporter], session, new AtomicDocumentExportPublisher(), operations: operations);
            var desktop = new DesktopExportCoordinator(
                new Dictionary<string, IDocumentExporter> { [contribution.Id] = exporter },
                conversion, session, new RecordingStateCoordinator(), files, messages, new ErrorHandlerFake());

            Assert.True(await desktop.ExportAsync(contribution));
            Assert.True(session.Snapshot.Revision > reviewedRevision);
            Assert.Equal("Edited during confirmation", Assert.IsType<ParagraphBlock>(
                session.Snapshot.FindFirstPage()!.Page!.Blocks[0]).PlainText);
            var exportedLines = await File.ReadAllLinesAsync(path);
            Assert.Contains("Reviewed content", exportedLines);
            Assert.DoesNotContain("Edited during confirmation", exportedLines);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public void FormatCompositionUsesTheConverterSuppliedByItsFactory()
    {
        using var session = new DocumentSession();
        using var operations = new DocumentOperationGate();
        var plugins = new PluginRegistry();
        var configured = new MarkdownExporter(
            [new MarkdownProjection("test.plugin", "sample", RenderBlock: _ => "Configured output")]);
        plugins.RegisterCore(core => core.AddExporter(
            new HostExporterContribution("test.markdown", "Configured Markdown", ".md", () => configured)));
        plugins.Seal();

        var composition = ImportExportCompositionFactory.Create(
            plugins, new ErrorHandlerFake(), session, operations, InlineApplicationDispatcher.Instance);

        Assert.Same(configured, composition.Exporters["test.markdown"]);
    }

    [Fact]
    public async Task BuiltInMarkdownUsesProjectionsRegisteredAfterTheFormatFactories()
    {
        using var session = new DocumentSession();
        using var operations = new DocumentOperationGate();
        var plugins = new PluginRegistry();
        DesktopComposition.RegisterBuiltInFormats(plugins);
        const string pluginId = "test.projection";
        const string typeId = "sample";
        var projection = new MarkdownProjection(pluginId, typeId,
            RenderBlock: _ => "Rendered by the projection",
            ParseBlock: text => text == "projection marker"
                ? new ExchangePluginContent(pluginId, typeId, 1, PluginPayload.EmptyObject, [])
                : null);
        plugins.RegisterCore(core => core.AddMarkdownProjection(
            new MarkdownProjectionContribution("test.markdown.projection", pluginId, typeId, projection)));
        plugins.Seal();

        var folder = Directory.CreateTempSubdirectory("tndrft-markdown-projection-");
        try
        {
            var inputPath = Path.Combine(folder.FullName, "input.md");
            var outputPath = Path.Combine(folder.FullName, "output.md");
            await File.WriteAllTextAsync(inputPath, "```\nprojection marker\n```\n");
            var composition = ImportExportCompositionFactory.Create(
                plugins, new ErrorHandlerFake(), session, operations, InlineApplicationDispatcher.Instance);

            Assert.True((await composition.Conversion.ImportAsync(inputPath)).Succeeded);
            var page = Assert.IsType<PageContent>(session.Snapshot.FindFirstPage()?.Page);
            var block = Assert.IsType<PluginBlock>(Assert.Single(page.Blocks));
            Assert.Equal(pluginId, block.PluginId);
            Assert.Equal(typeId, block.TypeId);

            var export = await composition.Conversion.PrepareExportAsync(composition.Exporters["tndrft.core.export.markdown"]);
            Assert.True((await composition.Conversion.ExportAsync(export, outputPath)).Succeeded);
            Assert.Contains("Rendered by the projection", await File.ReadAllTextAsync(outputPath), StringComparison.Ordinal);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task RegisteredTestFormatIsConstructedOnceAndHandlesImportAndExport()
    {
        using var session = new DocumentSession();
        using var operations = new DocumentOperationGate();
        var plugins = new PluginRegistry();
        const string prefix = "test-format:";
        int importersCreated = 0;
        int exportersCreated = 0;
        plugins.RegisterCore(core =>
        {
            core.AddImporter(new HostImporterContribution("test.import", "Test format", () =>
            {
                importersCreated++;
                return new TestDocumentFormat(prefix);
            }));
            core.AddExporter(new HostExporterContribution("test.export", "Test format", ".testdoc", () =>
            {
                exportersCreated++;
                return new TestDocumentFormat(prefix);
            }));
        });
        plugins.Seal();

        var folder = Directory.CreateTempSubdirectory("tndrft-test-format-");
        try
        {
            var inputPath = Path.Combine(folder.FullName, "input.testdoc");
            var outputPath = Path.Combine(folder.FullName, "output.testdoc");
            await File.WriteAllTextAsync(inputPath, "test-format:Imported title");
            var composition = ImportExportCompositionFactory.Create(
                plugins, new ErrorHandlerFake(), session, operations, InlineApplicationDispatcher.Instance);

            Assert.True((await composition.Conversion.ImportAsync(inputPath)).Succeeded);
            Assert.Equal("Imported title", session.Snapshot.Title);
            Assert.True((await composition.Conversion.ExportAsync(outputPath)).Succeeded);
            Assert.Equal("test-format:Imported title", await File.ReadAllTextAsync(outputPath));
            Assert.Equal(1, importersCreated);
            Assert.Equal(1, exportersCreated);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task PluginSnapshotRefreshesThePageSelectionWithoutChangingTheDocumentRevision()
    {
        using var session = new DocumentSession();
        var structure = new DocumentStructureService(session);
        var first = session.Snapshot.FindFirstPage()!;
        var second = await structure.AddPageAsync(structure.FindParent(first), "Second page");
        var state = new RecordingStateCoordinator();
        var editor = new EditorFake();
        using var navigator = new WorkspaceNavigator(session, editor, state);
        var paths = new AppPaths("TypendraftArchitectureChecks");
        var clock = new FixedClock();
        using var settings = new JsonPluginSettingsStore(paths);
        var factory = new PluginCapabilityFactory(
            session, structure, state, navigator, new AssetService(session, new LocalAssetFileReader()),
            editor, () => throw new InvalidOperationException("The editor host is unused in this test."),
            new RecordingMessages(), new Dialogs(), new ToolPanelService(), settings, new ErrorHandlerFake(),
            new FileDiagnosticLog(paths, "test", clock), clock);
        var context = factory.Create("test.snapshot");
        using var documentCapability = Assert.IsAssignableFrom<IDisposable>(context.Documents);
        using var editorCapability = Assert.IsAssignableFrom<IDisposable>(context.Editor);

        await navigator.NavigateAsync(first.Id);
        var before = await context.Documents.GetSnapshotAsync();
        Assert.Equal(first.Id, before.CurrentPageNodeId);

        await navigator.NavigateAsync(second.Id);
        Assert.Equal(second.Id, session.CurrentPageNodeId);
        Assert.Equal(before.Revision, session.Snapshot.Revision);
        var after = await context.Documents.GetSnapshotAsync();

        Assert.Equal(second.Id, after.CurrentPageNodeId);
        Assert.Equal(first.Id, before.CurrentPageNodeId);
        Assert.Equal(before.Revision, after.Revision);
        Assert.Same(Assert.Single(before.Nodes), Assert.Single(after.Nodes));
    }

    [Fact]
    public async Task WorkspaceNavigatorFlushesPagesAndClearsInvalidSelections()
    {
        var session = new DocumentSession();
        var editor = new EditorFake();
        var state = new RecordingStateCoordinator();
        var navigator = new WorkspaceNavigator(session, editor, state);
        var changes = 0;
        navigator.NavigationChanged += (_, _) => changes++;
        var page = session.Snapshot.FindFirstPage()!;

        await navigator.NavigateAsync(page.Id);
        Assert.True(navigator.IsPageSelected);
        Assert.Equal(1, editor.ShowCount);
        Assert.Equal(1, editor.FocusCount);
        var flushes = state.FlushCount;
        await navigator.NavigateAsync(page.Id);
        Assert.Equal(flushes, state.FlushCount);

        var structure = new DocumentStructureService(session);
        var added = await structure.AddPageAsync(structure.FindParent(page), "Other");
        Assert.True(await structure.DeleteAsync(page));
        Assert.False(navigator.IsPageSelected);
        Assert.True(editor.ClearCount > 0);

        await navigator.NavigateAsync(added.Id);
        await session.LoadDocumentAsync(DocumentProject.CreateNew("replacement"), null, false);
        Assert.False(navigator.IsPageSelected);
        navigator.Dispose();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => navigator.NavigateAsync(Guid.NewGuid()));
        Assert.True(changes >= 3);
    }

    [Fact]
    public async Task WorkspaceNavigatorSkipsFlushForCleanEditorButFlushesPendingEditor()
    {
        var session = new DocumentSession();
        var editor = new EditorFake { SynchronizationState = EditorSynchronizationState.Clean };
        var state = new RecordingStateCoordinator();
        using var navigator = new WorkspaceNavigator(session, editor, state);
        var first = session.Snapshot.FindFirstPage()!;
        var structure = new DocumentStructureService(session);
        var second = await structure.AddPageAsync(structure.FindParent(first), "Second");

        await navigator.NavigateAsync(first.Id);
        Assert.Equal(0, state.FlushCount);

        editor.SynchronizationState = EditorSynchronizationState.Pending;
        await navigator.NavigateAsync(second.Id);
        Assert.Equal(1, state.FlushCount);
    }

    [Fact]
    public async Task WorkspaceNavigatorDoesNotFlushAnEditorWithoutAcceptedChanges()
    {
        var session = new DocumentSession();
        var editor = new EditorFake { SynchronizationState = EditorSynchronizationState.Unknown };
        var state = new RecordingStateCoordinator();
        using var navigator = new WorkspaceNavigator(session, editor, state);
        var first = session.Snapshot.FindFirstPage()!;
        var structure = new DocumentStructureService(session);
        var second = await structure.AddPageAsync(structure.FindParent(first), "Second");

        await navigator.NavigateAsync(first.Id);
        await navigator.NavigateAsync(second.Id);

        Assert.Equal(0, state.FlushCount);
        Assert.Equal(second.Page!.Id, editor.LastPageId);
    }

    private sealed class PresentationFixture
    {
        public PresentationFixture()
        {
            var close = new DocumentClosePipeline(Session, State, Messages, Recovery);
            Documents = new DocumentService(Session, Repository, Clock);
            Conversion = new ImportExportCoordinator(
                [new MarkdownImporterFake()], [], Session, new AtomicDocumentExportPublisher());
            Workflow = new MainWindowDocumentWorkflow(
                Session, Documents, Conversion, Files, Messages, State, close, Navigator, FileDrops);
            Binding = new MainWindowEditorBinding(Session, Editor, Errors, Navigator);
        }

        public DocumentSession Session { get; } = new(new FixedClock());
        public MemoryRepository Repository { get; } = new();
        public FixedClock Clock { get; } = new();
        public RecordingStateCoordinator State { get; } = new();
        public RecordingMessages Messages { get; } = new();
        public NullRecovery Recovery { get; } = new();
        public Dialogs Files { get; } = new();
        public NavigatorFake Navigator { get; } = new();
        public FileDropsFake FileDrops { get; } = new();
        public EditorFake Editor { get; } = new();
        public ErrorHandlerFake Errors { get; } = new();
        public DocumentService Documents { get; }
        public ImportExportCoordinator Conversion { get; }
        public MainWindowDocumentWorkflow Workflow { get; }
        public MainWindowEditorBinding Binding { get; }

        public MainWindowViewModel CreateViewModel()
            => new(new MainWindowViewModelDependencies(
                Session,
                Workflow,
                Binding,
                Errors,
                new ProductIdentity("Test Product", "Test documents", "Test Core", "TestStorage")));
    }

    private sealed class FixedClock : IClock { public DateTimeOffset UtcNow => DateTimeOffset.UnixEpoch; }
    private sealed class TestDocumentFormat(string prefix) : IDocumentImporter, IDocumentExporter
    {
        public IReadOnlyCollection<string> SupportedExtensions { get; } = [".testdoc"];

        public async Task<DocumentProject> ImportAsync(string path, CancellationToken cancellationToken = default)
        {
            var content = await File.ReadAllTextAsync(path, cancellationToken);
            if (!content.StartsWith(prefix, StringComparison.Ordinal))
                throw new InvalidDataException("The test format prefix is missing.");
            return DocumentProject.CreateNew(content[prefix.Length..]);
        }

        public Task ExportAsync(DocumentProject project, string path, CancellationToken cancellationToken = default)
            => File.WriteAllTextAsync(path, prefix + project.Document.Title, cancellationToken);
    }

    private sealed class MemoryRepository : IProjectRepository
    {
        public DocumentProject Loaded { get; set; } = DocumentProject.CreateNew("Loaded");
        public bool ThrowOnLoad { get; set; }
        public bool ThrowOnSave { get; set; }
        public Task<DocumentProject> LoadAsync(string path, CancellationToken cancellationToken = default)
            => ThrowOnLoad ? Task.FromException<DocumentProject>(new IOException("load failed")) : Task.FromResult(Loaded);
        public Task<ProjectSaveResult> SaveAsync(
            string path, DocumentProject project, CancellationToken cancellationToken = default)
            => ThrowOnSave
                ? Task.FromException<ProjectSaveResult>(new IOException("save failed"))
                : Task.FromResult(new ProjectSaveResult(project));
    }
    private sealed class MarkdownImporterFake : IDocumentImporter
    {
        public IReadOnlyCollection<string> SupportedExtensions { get; } = [".md"];
        public Task<DocumentProject> ImportAsync(string path, CancellationToken cancellationToken = default)
            => Task.FromResult(DocumentProject.CreateNew("Imported"));
    }
    private sealed class RecordingStateCoordinator : IDocumentStateCoordinator
    {
        public int FlushCount { get; private set; }
        public void Register(Func<CancellationToken, Task> flushParticipant) { }
        public Task FlushAsync(CancellationToken cancellationToken = default)
        {
            FlushCount++;
            return Task.CompletedTask;
        }
    }
    private sealed class RecordingMessages : IMessageService
    {
        public List<string> Info { get; } = [];
        public List<string> Errors { get; } = [];
        public Func<string, Task<bool>>? Confirm { get; init; }
        public Task ShowInfoAsync(string message, string? title = null) { Info.Add(message); return Task.CompletedTask; }
        public Task ShowErrorAsync(string message, string? title = null) { Errors.Add(message); return Task.CompletedTask; }
        public Task<bool> ConfirmAsync(string message, string? title = null) => Confirm?.Invoke(message) ?? Task.FromResult(true);
        public Task<UnsavedChangesChoice> AskSaveChangesAsync(string message = "Save changes before continuing?", string? title = null)
            => Task.FromResult(UnsavedChangesChoice.Discard);
        public Task<string?> PromptAsync(string message, string initialValue = "", string? title = null) => Task.FromResult<string?>(null);
        public Task<string?> PromptMultilineAsync(string message, string initialValue = "", string? title = null) => Task.FromResult<string?>(null);
    }
    private sealed class NullRecovery : IDocumentRecoveryService
    {
        public Task SaveAsync(DocumentProject project, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<DocumentRecoverySnapshot?> GetLatestAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<DocumentRecoverySnapshot?>(null);
        public Task DeleteAsync(Guid documentId, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
    private sealed class Dialogs : IFileDialogService
    {
        public string? OpenProjectResult { get; set; }
        public string? SaveProjectResult { get; set; }
        public string? SaveFileResult { get; init; }
        public string? OpenFileResult { get; set; }
        public Task<string?> OpenFileAsync(string title, IReadOnlyList<FileDialogFilter> filters, CancellationToken cancellationToken = default) => Task.FromResult(OpenFileResult);
        public Task<string?> SaveFileAsync(string title, string suggestedFileName, string defaultExtension, IReadOnlyList<FileDialogFilter> filters, CancellationToken cancellationToken = default) => Task.FromResult(SaveFileResult);
        public Task<string?> OpenProjectAsync(CancellationToken cancellationToken = default) => Task.FromResult(OpenProjectResult);
        public Task<string?> SaveProjectAsync(string suggestedFileName, CancellationToken cancellationToken = default) => Task.FromResult(SaveProjectResult);
        public Task<string?> OpenImageAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
        public Task<string?> OpenPdfAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
    }
    private sealed class NavigatorFake : IWorkspaceNavigator
    {
        public Guid? SelectedNodeId { get; private set; }
        public bool IsPageSelected { get; private set; }
        public event EventHandler<WorkspaceNavigationChangedEventArgs>? NavigationChanged;
        public Task NavigateAsync(Guid? nodeId, CancellationToken cancellationToken = default)
        {
            SelectedNodeId = nodeId;
            IsPageSelected = nodeId is not null;
            NavigationChanged?.Invoke(this, new WorkspaceNavigationChangedEventArgs(nodeId, "Page", IsPageSelected));
            return Task.CompletedTask;
        }
        public void Raise(WorkspaceNavigationChangedEventArgs value)
        {
            SelectedNodeId = value.NodeId;
            IsPageSelected = value.IsPage;
            NavigationChanged?.Invoke(this, value);
        }
    }
    private sealed class FileDropsFake : IFileDropRouter
    {
        public bool Handled { get; set; }
        public bool CanHandle(string path) => Handled;
        public ValueTask<bool> HandleAsync(string path, CancellationToken cancellationToken = default)
            => ValueTask.FromResult(Handled);
    }
    private sealed class EditorFake : IPageEditorGateway
    {
        public EditorSynchronizationState SynchronizationState { get; set; } = EditorSynchronizationState.Unknown;
        public bool IsAttached => true;
        public double Zoom { get; private set; }
        public int ShowCount { get; private set; }
        public Guid? LastPageId { get; private set; }
        public int ClearCount { get; private set; }
        public int FocusCount { get; private set; }
        public List<EditorCommand> Commands { get; } = [];
        public List<(string Command, object? Argument)> PluginCommands { get; } = [];
        public List<JsonObject> Insertions { get; } = [];
        public event EventHandler? ContentChanged;
        public event EventHandler<EditorPageSnapshotEventArgs>? SnapshotCommitted;
        public event EventHandler<EditorStatusChangedEventArgs>? StatusChanged;
        public event EventHandler<EditorPluginMessageEventArgs>? MessageReceived { add { } remove { } }
        public void ShowPage(PageContent page, DocumentSnapshot snapshot)
        {
            ShowCount++;
            LastPageId = page.Id;
        }
        public void Clear() => ClearCount++;
        public Task FlushAsync(CancellationToken cancellationToken = default)
        {
            FlushCount++;
            return Task.CompletedTask;
        }
        public int FlushCount { get; private set; }
        public void CompleteSnapshotPersistence(Guid pageContentId, bool succeeded)
            => SynchronizationState = succeeded
                ? EditorSynchronizationState.Clean
                : EditorSynchronizationState.Pending;
        public void Focus() => FocusCount++;
        public void InsertContent(JsonObject node, JsonObject? assets = null, EditorInsertionPlacement placement = EditorInsertionPlacement.Selection) => Insertions.Add(node);
        public void ExecuteCommand(EditorCommand command) => Commands.Add(command);
        public void ExecutePluginCommand(string command, object? argument) => PluginCommands.Add((command, argument));
        public void SetZoom(double zoomFactor) => Zoom = zoomFactor;
        public void Send(string pluginId, string messageType, JsonNode? payload = null, int contractVersion = 1) { }
        public void RaiseContentChanged()
        {
            SynchronizationState = EditorSynchronizationState.Pending;
            ContentChanged?.Invoke(this, EventArgs.Empty);
        }
        public void RaiseSnapshot(EditorPageSnapshotEventArgs value) => SnapshotCommitted?.Invoke(this, value);
        public void RaiseStatus(EditorStatusChangedEventArgs value) => StatusChanged?.Invoke(this, value);
    }
    private sealed class ErrorHandlerFake : IErrorHandler
    {
        public string LogsDirectory => string.Empty;
        public void Run(string operation, Action action, bool notifyUser = true) => action();
        public Task RunAsync(string operation, Func<Task> action, bool notifyUser = true) => action();
        public void Report(Exception exception, string operation, bool notifyUser = true) { }
    }
}
