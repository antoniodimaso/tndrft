using System.Collections.Immutable;
using tndrft.Application.Abstractions;
using tndrft.Application.Results;
using tndrft.Application.Services;
using tndrft.Domain.Blocks;
using tndrft.Domain.Documents;
using tndrft.Extensibility.Contracts;
using tndrft.Plugin.SDK;
using tndrft.UI.Contracts;

namespace tndrft.Avalonia.Composition;





internal sealed class PluginCapabilityFactory(
    DocumentSession session,
    DocumentStructureService structure,
    IDocumentStateCoordinator stateCoordinator,
    IWorkspaceNavigator navigator,
    AssetService assets,
    IEditorPluginChannel editor,
    Func<IEditorHost> editorHost,
    IMessageService messages,
    IFileDialogService files,
    IToolPanelService toolPanels,
    IPluginValueSettingsStore settings,
    IErrorHandler errors,
    IDiagnosticLog diagnosticLog,
    IClock clock)
{
    private readonly SnapshotCache _snapshotCache = new();

    public PluginContext Create(string pluginId)
        => Create(pluginId, null);

    public PluginContext Create(string pluginId, string? packagePath)
        => new(
            pluginId,
            new DocumentHost(pluginId, session, structure, stateCoordinator, navigator, _snapshotCache),
            new EditorHost(pluginId, session, editor, editorHost),
            new AssetHost(session, assets),
            new InteractionHost(messages, files, toolPanels),
            new SettingsHost(pluginId, settings),
            new Logger(pluginId, errors, diagnosticLog),
            new Clock(clock),
            CancellationToken.None,
            packagePath is null ? null : new PackageAssetHost(packagePath),
            new LazyDocumentHost(session));

    private sealed class LazyDocumentHost(DocumentSession session) : IPluginLazyDocumentCapability
    {
        public ValueTask<PluginDocumentOutline> GetOutlineAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var snapshot = session.Snapshot;
            return ValueTask.FromResult(new PluginDocumentOutline(
                snapshot.DocumentId,
                snapshot.Title,
                snapshot.Revision,
                session.CurrentPageNodeId,
                snapshot.Document.Nodes.Select(ToOutline).ToImmutableArray()));
        }

        public ValueTask<PluginDocumentPageSnapshot?> GetPageAsync(
            Guid pageNodeId,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!session.Index.TryGetNode(pageNodeId, out var node) || node?.Page is null)
                return ValueTask.FromResult<PluginDocumentPageSnapshot?>(null);

            var annotations = ImmutableArray.CreateBuilder<PluginInlineAnnotationSnapshot>();
            var page = new PluginDocumentPageSnapshot(
                session.Snapshot.DocumentId,
                pageNodeId,
                session.Snapshot.Revision,
                ToPageSnapshot(node, annotations),
                annotations.ToImmutable());
            return ValueTask.FromResult<PluginDocumentPageSnapshot?>(page);
        }

        private static PluginDocumentOutlineNode ToOutline(DocumentNode node)
            => new(
                node.Id,
                node.Title,
                node.IsPage ? PluginDocumentNodeKind.Page : PluginDocumentNodeKind.Section,
                node.Page?.Id,
                node.Children.Select(ToOutline).ToImmutableArray());

        private static PluginDocumentNodeSnapshot ToPageSnapshot(
            DocumentNode node,
            ImmutableArray<PluginInlineAnnotationSnapshot>.Builder annotations)
            => new(
                node.Id,
                node.Title,
                PluginDocumentNodeKind.Page,
                node.Page!.Id,
                CollectPluginContent(node, annotations),
                []);

        private static ImmutableArray<PluginContentSnapshot> CollectPluginContent(
            DocumentNode pageNode,
            ImmutableArray<PluginInlineAnnotationSnapshot>.Builder annotations)
        {
            var result = ImmutableArray.CreateBuilder<PluginContentSnapshot>();
            foreach (var block in pageNode.Page!.Blocks)
            {
                if (block is PluginBlock plugin)
                    result.Add(new PluginContentSnapshot(plugin.Id, plugin.PluginId, plugin.TypeId,
                        plugin.SchemaVersion, plugin.Data, plugin.AssetIds, Inline: false));
                else if (block is ParagraphBlock paragraph)
                    AddInline(paragraph.Runs, pageNode.Id, pageNode.Page.Id, result, annotations);
                else if (block is ListBlock list)
                    foreach (var item in list.Items)
                        AddInline(item.Runs, pageNode.Id, pageNode.Page.Id, result, annotations);
            }
            return result.ToImmutable();
        }

        private static void AddInline(
            IEnumerable<InlineRun> runs,
            Guid pageNodeId,
            Guid pageContentId,
            ImmutableArray<PluginContentSnapshot>.Builder result,
            ImmutableArray<PluginInlineAnnotationSnapshot>.Builder annotations)
        {
            foreach (var run in runs)
            {
                if (run.PluginContent is { } plugin)
                    result.Add(new PluginContentSnapshot(run.Id, plugin.PluginId, plugin.TypeId,
                        plugin.SchemaVersion, plugin.Data, plugin.AssetIds, Inline: true));
                foreach (var mark in run.Marks.IsDefault ? [] : run.Marks)
                    annotations.Add(new PluginInlineAnnotationSnapshot(
                        mark.Id, pageNodeId, pageContentId, run.Id, run.Text,
                        mark.PluginId, mark.TypeId, mark.SchemaVersion, mark.Payload));
            }
        }
    }

    private sealed class DocumentHost : IPluginDocumentCapability, IDisposable
    {
        private readonly string _pluginId;
        private readonly DocumentSession _session;
        private readonly DocumentStructureService _structure;
        private readonly IDocumentStateCoordinator _stateCoordinator;
        private readonly IWorkspaceNavigator _navigator;
        private readonly SnapshotCache _snapshotCache;
        private long _observedRevision;
        private bool _disposed;

        public DocumentHost(
            string pluginId,
            DocumentSession session,
            DocumentStructureService structure,
            IDocumentStateCoordinator stateCoordinator,
            IWorkspaceNavigator navigator,
            SnapshotCache snapshotCache)
        {
            _pluginId = pluginId;
            _session = session;
            _structure = structure;
            _stateCoordinator = stateCoordinator;
            _navigator = navigator;
            _snapshotCache = snapshotCache;
            _observedRevision = session.Snapshot.Revision;
            _session.DocumentChanged += OnDocumentChanged;
            _session.ProjectChanged += OnProjectChanged;
        }

        public event EventHandler<PluginDocumentChangedEventArgs>? Changed;

        public ValueTask<PluginDocumentSnapshot> GetSnapshotAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            lock (_snapshotCache.Gate)
            {
                var snapshot = _session.Snapshot;
                if (_snapshotCache.Value is not null && _snapshotCache.Revision == snapshot.Revision)
                    return ValueTask.FromResult(_snapshotCache.Value);

                var annotations = ImmutableArray.CreateBuilder<PluginInlineAnnotationSnapshot>();
                _snapshotCache.Value = new PluginDocumentSnapshot(
                    snapshot.DocumentId,
                    snapshot.Title,
                    snapshot.Revision,
                    _session.CurrentPageNodeId,
                    snapshot.Document.Nodes.Select(node => ToSnapshot(node, annotations)).ToImmutableArray(),
                    snapshot.Document.PluginStates.Select(state => new PluginDocumentStateSnapshot(
                        state.PluginId, state.TypeId, state.SchemaVersion, state.Data, state.AssetIds)).ToImmutableArray(),
                    annotations.ToImmutable());
                _snapshotCache.Revision = snapshot.Revision;
                return ValueTask.FromResult(_snapshotCache.Value);
            }
        }

        public ValueTask<PluginOperationResult> ExecuteAsync(
            PluginDocumentRequest request,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return request switch
            {
                SelectPluginPageRequest select => SelectPage(select, cancellationToken),
                OpenPluginPageRequest open => OpenPage(open, cancellationToken),
                CreatePluginChapterRequest create => CreateChapter(create, cancellationToken),
                CreatePluginPageRequest create => CreatePage(create, cancellationToken),
                RenamePluginNodeRequest rename => RenameNode(rename, cancellationToken),
                DeletePluginNodeRequest delete => DeleteNode(delete, cancellationToken),
                MovePluginNodeRequest move => MoveNode(move, cancellationToken),
                UpsertPluginStateRequest upsert => UpsertState(upsert, cancellationToken),
                _ => ValueTask.FromResult(PluginOperationResult.Failure(
                    $"Unsupported document request '{request.GetType().Name}'."))
            };
        }

        private ValueTask<PluginOperationResult> SelectPage(SelectPluginPageRequest request, CancellationToken cancellationToken)
            => NavigateAsync(request, cancellationToken);

        private async ValueTask<PluginOperationResult> OpenPage(OpenPluginPageRequest request, CancellationToken cancellationToken)
        {
            await _navigator.OpenPageAsync(
                request.PageNodeId,
                request.Mode == PluginPageOpenMode.NewTab,
                cancellationToken).ConfigureAwait(true);
            return _navigator.SelectedNodeId == request.PageNodeId
                ? PluginOperationResult.Success()
                : PluginOperationResult.Failure("The requested page could not be opened.");
        }

        private async ValueTask<PluginOperationResult> CreateChapter(CreatePluginChapterRequest request, CancellationToken cancellationToken)
        {
            await _stateCoordinator.FlushAsync(cancellationToken).ConfigureAwait(true);
            var node = await _structure.AddChapterAsync(
                FindNode(request.ParentNodeId), request.Title, cancellationToken).ConfigureAwait(true);
            return PluginOperationResult.Success(nodeId: node.Id);
        }

        private async ValueTask<PluginOperationResult> CreatePage(CreatePluginPageRequest request, CancellationToken cancellationToken)
        {
            await _stateCoordinator.FlushAsync(cancellationToken).ConfigureAwait(true);
            var node = await _structure.AddPageAsync(
                FindNode(request.ParentNodeId), request.Title, cancellationToken).ConfigureAwait(true);
            return PluginOperationResult.Success(nodeId: node.Id);
        }

        private async ValueTask<PluginOperationResult> RenameNode(RenamePluginNodeRequest request, CancellationToken cancellationToken)
        {
            if (!TryFindNode(request.NodeId, out var node))
                return PluginOperationResult.Failure("The document node no longer exists.");
            return await _structure.RenameAsync(node, request.Title, cancellationToken).ConfigureAwait(true)
                ? PluginOperationResult.Success(nodeId: request.NodeId)
                : PluginOperationResult.Failure("The document node could not be renamed.");
        }

        private async ValueTask<PluginOperationResult> DeleteNode(DeletePluginNodeRequest request, CancellationToken cancellationToken)
        {
            await _stateCoordinator.FlushAsync(cancellationToken).ConfigureAwait(true);
            if (!TryFindNode(request.NodeId, out var node))
                return PluginOperationResult.Failure("The document node no longer exists.");
            if (!await _structure.DeleteAsync(node, cancellationToken).ConfigureAwait(true))
                return PluginOperationResult.Failure("The last page cannot be deleted.");
            return PluginOperationResult.Success(nodeId: _session.Snapshot.FindFirstPage()?.Id);
        }

        private async ValueTask<PluginOperationResult> MoveNode(MovePluginNodeRequest request, CancellationToken cancellationToken)
        {
            await _stateCoordinator.FlushAsync(cancellationToken).ConfigureAwait(true);
            if (!TryFindNode(request.NodeId, out var node))
                return PluginOperationResult.Failure("The document node no longer exists.");
            var target = FindNode(request.TargetNodeId);
            var placement = request.Placement switch
            {
                PluginDocumentNodeMovePlacement.Before => DocumentNodeMovePlacement.Before,
                PluginDocumentNodeMovePlacement.Inside => DocumentNodeMovePlacement.Inside,
                PluginDocumentNodeMovePlacement.After => DocumentNodeMovePlacement.After,
                _ => DocumentNodeMovePlacement.Root
            };
            return await _structure.MoveAsync(node, target, placement, cancellationToken).ConfigureAwait(true)
                ? PluginOperationResult.Success(nodeId: request.NodeId)
                : PluginOperationResult.Failure("The requested document move is not valid.");
        }

        private DocumentNode? FindNode(Guid? nodeId)
            => nodeId is { } id && TryFindNode(id, out var node) ? node : null;

        private bool TryFindNode(Guid nodeId, out DocumentNode node)
            => _session.Index.TryGetNode(nodeId, out node!);

        private async ValueTask<PluginOperationResult> NavigateAsync(SelectPluginPageRequest request, CancellationToken cancellationToken)
        {
            await _navigator.NavigateAsync(request.PageNodeId, cancellationToken).ConfigureAwait(true);
            return _navigator.SelectedNodeId == request.PageNodeId
                ? PluginOperationResult.Success()
                : PluginOperationResult.Failure("The selected page could not be selected.");
        }

        private async ValueTask<PluginOperationResult> UpsertState(UpsertPluginStateRequest request, CancellationToken cancellationToken)
        {
            var result = await _session.ExecuteAsync(
                new UpsertPluginDocumentStateCommand(
                    _pluginId, request.TypeId, request.SchemaVersion, request.Payload, request.AssetIds),
                request.ExpectedRevision,
                cancellationToken).ConfigureAwait(true);
            return result.Succeeded
                ? PluginOperationResult.Success()
                : PluginOperationResult.Failure(result.Error ?? "The plug-in state could not be updated.");
        }

        private void OnDocumentChanged(object? sender, DocumentChangedEventArgs args)
        {
            InvalidateSnapshotCache();
            _observedRevision = args.Revision;
            Changed?.Invoke(this, new PluginDocumentChangedEventArgs(new PluginDocumentChangeSet(
                args.PreviousRevision, args.Revision,
                args.Changes.NodeIds, args.Changes.PageIds, args.Changes.BlockIds,
                args.Changes.AssetIds, args.Changes.PluginStateKeys,
                args.Changes.StructureChanged, args.Changes.AffectsEntireDocument)));
        }

        private void OnProjectChanged(object? sender, EventArgs args)
        {
            InvalidateSnapshotCache();
            var revision = _session.Snapshot.Revision;
            var previousRevision = _observedRevision;
            _observedRevision = revision;
            Changed?.Invoke(this, new PluginDocumentChangedEventArgs(new PluginDocumentChangeSet(
                previousRevision,
                revision,
                [],
                [],
                [],
                [],
                ImmutableHashSet.Create<string>(StringComparer.Ordinal),
                StructureChanged: true,
                AffectsEntireDocument: true)));
        }

        private void InvalidateSnapshotCache()
        {
            _snapshotCache.Invalidate();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _session.DocumentChanged -= OnDocumentChanged;
            _session.ProjectChanged -= OnProjectChanged;
            Changed = null;
        }

        private static PluginDocumentNodeSnapshot ToSnapshot(
            DocumentNode node,
            ImmutableArray<PluginInlineAnnotationSnapshot>.Builder annotations)
            => new(
                node.Id,
                node.Title,
                node.IsPage ? PluginDocumentNodeKind.Page : PluginDocumentNodeKind.Section,
                node.Page?.Id,
                node.Page is null ? [] : CollectPluginContent(node, annotations),
                node.Children.Select(child => ToSnapshot(child, annotations)).ToImmutableArray());

        private static ImmutableArray<PluginContentSnapshot> CollectPluginContent(
            DocumentNode pageNode,
            ImmutableArray<PluginInlineAnnotationSnapshot>.Builder annotations)
        {
            var result = ImmutableArray.CreateBuilder<PluginContentSnapshot>();
            foreach (var block in pageNode.Page!.Blocks)
            {
                if (block is PluginBlock plugin)
                {
                    result.Add(new PluginContentSnapshot(plugin.Id, plugin.PluginId, plugin.TypeId,
                        plugin.SchemaVersion, plugin.Data, plugin.AssetIds, Inline: false));
                }
                else if (block is ParagraphBlock paragraph)
                {
                    AddInline(paragraph.Runs, pageNode.Id, pageNode.Page.Id, result, annotations);
                }
                else if (block is ListBlock list)
                {
                    foreach (var item in list.Items)
                        AddInline(item.Runs, pageNode.Id, pageNode.Page.Id, result, annotations);
                }
            }
            return result.ToImmutable();
        }

        private static void AddInline(
            IEnumerable<InlineRun> runs,
            Guid pageNodeId,
            Guid pageContentId,
            ImmutableArray<PluginContentSnapshot>.Builder result,
            ImmutableArray<PluginInlineAnnotationSnapshot>.Builder annotations)
        {
            foreach (var run in runs)
            {
                if (run.PluginContent is { } plugin)
                {
                    result.Add(new PluginContentSnapshot(run.Id, plugin.PluginId, plugin.TypeId,
                        plugin.SchemaVersion, plugin.Data, plugin.AssetIds, Inline: true));
                }

                foreach (var mark in run.Marks.IsDefault ? [] : run.Marks)
                {
                    annotations.Add(new PluginInlineAnnotationSnapshot(
                        mark.Id,
                        pageNodeId,
                        pageContentId,
                        run.Id,
                        run.Text,
                        mark.PluginId,
                        mark.TypeId,
                        mark.SchemaVersion,
                        mark.Payload));
                }
            }
        }
    }

    private sealed class SnapshotCache
    {
        public object Gate { get; } = new();
        public PluginDocumentSnapshot? Value { get; set; }
        public long Revision { get; set; } = -1;

        public void Invalidate()
        {
            lock (Gate)
            {
                Value = null;
                Revision = -1;
            }
        }
    }

    private sealed class EditorHost : IPluginEditorCapability, IDisposable
    {
        private readonly string _pluginId;
        private readonly DocumentSession _session;
        private readonly IEditorPluginChannel _editor;
        private readonly Func<IEditorHost> _editorHost;
        private bool _disposed;

        private EventHandler<PluginEditorMessageReceivedEventArgs>? _messageReceived;
        public event EventHandler<PluginEditorMessageReceivedEventArgs>? MessageReceived
        {
            add
            {
                if (_messageReceived is null) _editor.MessageReceived += OnMessageReceived;
                _messageReceived += value;
            }
            remove
            {
                _messageReceived -= value;
                if (_messageReceived is null) _editor.MessageReceived -= OnMessageReceived;
            }
        }

        public EditorHost(
            string pluginId,
            DocumentSession session,
            IEditorPluginChannel editor,
            Func<IEditorHost> editorHost)
        {
            _pluginId = pluginId;
            _session = session;
            _editor = editor;
            _editorHost = editorHost;
        }

        public bool IsPageSelected => _editor.IsAttached && _session.CurrentPageNodeId is not null;

        public async ValueTask<PluginOperationResult<PluginEditorSelectionSnapshot>> GetSelectionAsync(
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!IsPageSelected || _session.CurrentPageNodeId is not Guid pageNodeId)
            {
                return PluginOperationResult.Failure<PluginEditorSelectionSnapshot>(
                    "There is no active page selection.");
            }

            var requestId = Guid.NewGuid().ToString("N");
            var completion = new TaskCompletionSource<PluginEditorMessageReceivedEventArgs>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            EventHandler<PluginEditorMessageReceivedEventArgs>? handler = null;
            handler = (_, message) =>
            {
                if (!string.Equals(message.MessageType, "selection", StringComparison.Ordinal)
                    || !string.Equals(
                        message.Payload["requestId"]?.GetValue<string>(),
                        requestId,
                        StringComparison.Ordinal))
                {
                    return;
                }
                completion.TrySetResult(message);
            };

            MessageReceived += handler;
            try
            {
                _editorHost().ExecuteEditorCommand(
                    "getSelection",
                    new { pluginId = _pluginId, requestId });
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(TimeSpan.FromSeconds(5));
                var message = await completion.Task.WaitAsync(timeout.Token).ConfigureAwait(true);
                var payload = message.Payload.ToJsonObject();
                return PluginOperationResult.Success(new PluginEditorSelectionSnapshot(
                    pageNodeId,
                    payload["text"]?.GetValue<string>() ?? string.Empty,
                    payload["isCollapsed"]?.GetValue<bool>() ?? true));
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return PluginOperationResult.Failure<PluginEditorSelectionSnapshot>(
                    "The editor selection request timed out.");
            }
            catch (Exception exception) when (exception is InvalidOperationException or System.Text.Json.JsonException)
            {
                return PluginOperationResult.Failure<PluginEditorSelectionSnapshot>(
                    $"The editor returned an invalid selection: {exception.Message}");
            }
            finally
            {
                MessageReceived -= handler;
            }
        }

        private void OnMessageReceived(object? sender, EditorPluginMessageEventArgs message)
        {
            if (string.Equals(message.PluginId, _pluginId, StringComparison.Ordinal)
                && message.Payload is System.Text.Json.Nodes.JsonObject payload)
                _messageReceived?.Invoke(this, new PluginEditorMessageReceivedEventArgs(
                    message.MessageType,
                    PluginPayload.FromJsonObject(payload),
                    message.ContractVersion,
                    message.MessageId,
                    message.PageId,
                    message.Generation));
        }

        public ValueTask<PluginOperationResult> ExecuteAsync(
            PluginEditorRequest request,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            switch (request)
            {
                case InsertPluginContentRequest insert:
                    var assetBindings = insert.AssetIds.IsDefaultOrEmpty
                        ? null
                        : new System.Text.Json.Nodes.JsonObject(insert.AssetIds
                            .Distinct()
                            .ToDictionary(
                                id => id.ToString("D"),
                                id => (System.Text.Json.Nodes.JsonNode?)new System.Text.Json.Nodes.JsonObject
                                {
                                    ["projectAssetId"] = id.ToString("D")
                                }));
                    _editorHost().InsertContent(
                        insert.EditorNode.ToJsonObject(),
                        assetBindings,
                        placement: insert.Placement == PluginEditorInsertionPlacement.TopLevelAfterSelection
                            ? EditorInsertionPlacement.TopLevelAfterSelection
                            : EditorInsertionPlacement.Selection);
                    break;
                case ExecutePluginEditorActionRequest action:
                    _editorHost().ExecuteEditorCommand(action.ActionId, action.Argument?.ToJsonObject());
                    break;
                case ApplyPluginInlineMarkRequest apply:
                    _editorHost().ExecuteEditorCommand(
                        "applyPluginInlineMark",
                        CreateInlineMarkArgument(apply.AnnotationId, apply.TypeId, apply.SchemaVersion, apply.Payload));
                    break;
                case InsertPluginInlineMarkTextRequest insertMark:
                    var insertMarkArgument = CreateInlineMarkArgument(
                        insertMark.AnnotationId,
                        insertMark.TypeId,
                        insertMark.SchemaVersion,
                        insertMark.Payload);
                    insertMarkArgument["text"] = insertMark.Text;
                    insertMarkArgument["placement"] = insertMark.Placement.ToString();
                    _editorHost().ExecuteEditorCommand("insertPluginInlineMark", insertMarkArgument);
                    break;
                case UpdatePluginInlineMarkRequest update:
                    _editorHost().ExecuteEditorCommand(
                        "updatePluginInlineMark",
                        CreateInlineMarkArgument(update.AnnotationId, update.TypeId, update.SchemaVersion, update.Payload));
                    break;
                case RemovePluginInlineMarkRequest remove:
                    _editorHost().ExecuteEditorCommand(
                        "removePluginInlineMark",
                        new System.Text.Json.Nodes.JsonObject
                        {
                            ["annotationId"] = remove.AnnotationId.ToString("D")
                        });
                    break;
                case SendPluginEditorMessageRequest message:
                    _editor.Send(_pluginId, message.MessageType, message.Payload.ToJsonObject(), message.ContractVersion);
                    break;
                case RevealPluginAnnotationRequest reveal:
                    _editorHost().ExecuteEditorCommand(
                        "revealAnnotation",
                        new System.Text.Json.Nodes.JsonObject
                        {
                            ["pageNodeId"] = reveal.PageNodeId.ToString("D"),
                            ["annotationId"] = reveal.AnnotationId.ToString("D")
                        });
                    break;
                default:
                    return ValueTask.FromResult(PluginOperationResult.Failure(
                        $"Unsupported editor request '{request.GetType().Name}'."));
            }
            return ValueTask.FromResult(PluginOperationResult.Success());
        }

        private System.Text.Json.Nodes.JsonObject CreateInlineMarkArgument(
            Guid annotationId,
            string typeId,
            int schemaVersion,
            PluginPayload payload)
        {
            return new System.Text.Json.Nodes.JsonObject
            {
                ["annotationId"] = annotationId.ToString("D"),
                ["pluginId"] = _pluginId,
                ["typeId"] = typeId,
                ["schemaVersion"] = schemaVersion,
                ["data"] = payload.ToJsonObject()
            };
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _editor.MessageReceived -= OnMessageReceived;
            _messageReceived = null;
        }
    }

    private sealed class AssetHost(DocumentSession session, AssetService assets) : IPluginAssetCapability
    {
        public ValueTask<PluginAssetInfo?> FindAsync(
            Guid assetId,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var asset = session.Snapshot.FindAsset(assetId);
            return ValueTask.FromResult(asset is null
                ? null
                : new PluginAssetInfo(asset.Id, asset.FileName, asset.MediaType, asset.Length, asset.Sha256));
        }

        public async ValueTask<PluginOperationResult<Guid>> ImportAsync(
            PluginAssetImportRequest request,
            CancellationToken cancellationToken = default)
        {
            try
            {
                var asset = await assets.AddFileAsync(request.Path, cancellationToken).ConfigureAwait(false);
                return PluginOperationResult.Success(asset.Id);
            }
            catch (Exception exception) when (ExceptionPolicy.IsOperational(exception))
            {
                return PluginOperationResult.Failure<Guid>(exception.Message);
            }
        }

        public async ValueTask<Stream?> OpenReadAsync(
            Guid assetId,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var asset = session.Snapshot.FindAsset(assetId);
            return asset is null ? null : await asset.Content.OpenReadAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private sealed class InteractionHost(
        IMessageService messages,
        IFileDialogService files,
        IToolPanelService toolPanels) : IPluginInteractionCapability
    {
        public async ValueTask<string?> PromptAsync(
            PluginPromptRequest request,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return request.Multiline
                ? await messages.PromptMultilineAsync(request.Message, request.InitialValue, request.Title).ConfigureAwait(false)
                : await messages.PromptAsync(request.Message, request.InitialValue, request.Title).ConfigureAwait(false);
        }

        public async ValueTask<string?> PickFileAsync(
            PluginFilePickerRequest request,
            CancellationToken cancellationToken = default)
            => await files.OpenFileAsync(
                request.Title,
                request.Filters.Select(filter => new FileDialogFilter(filter.Name, filter.Extensions)).ToArray(),
                cancellationToken).ConfigureAwait(false);

        public async ValueTask ShowInfoAsync(
            string message,
            string? title = null,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await messages.ShowInfoAsync(message, title).ConfigureAwait(false);
        }

        public async ValueTask<bool> ConfirmAsync(
            string message,
            string? title = null,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return await messages.ConfirmAsync(message, title).ConfigureAwait(false);
        }

        public ValueTask ShowPanelAsync(string panelId, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            toolPanels.Show(panelId);
            return ValueTask.CompletedTask;
        }

        public ValueTask<PluginOperationResult> OpenExternalUriAsync(
            string uri,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(uri))
                return ValueTask.FromResult(PluginOperationResult.Failure("The external URI is empty."));

            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = uri,
                    UseShellExecute = true
                });
                return ValueTask.FromResult(PluginOperationResult.Success());
            }
            catch (Exception exception) when (ExceptionPolicy.IsOperational(exception))
            {
                return ValueTask.FromResult(PluginOperationResult.Failure(
                    $"The default browser could not open the URI: {exception.Message}"));
            }
        }
    }

    private sealed class SettingsHost(
        string pluginId,
        IPluginValueSettingsStore settings) : IPluginSettingsCapability
    {
        public ValueTask<string?> GetAsync(string key, CancellationToken cancellationToken = default)
            => new(settings.GetValueAsync(pluginId, key, cancellationToken));

        public ValueTask SetAsync(string key, string? value, CancellationToken cancellationToken = default)
            => new(settings.SetValueAsync(pluginId, key, value, cancellationToken));
    }

    private sealed class Logger(
        string pluginId,
        IErrorHandler errors,
        IDiagnosticLog diagnosticLog) : IPluginLogger
    {
        public void Debug(string message) => Write("debug", message);
        public void Info(string message) => Write("info", message);
        public void Warn(string message) => Write("warning", message);

        public void LogError(Exception exception, string message)
            => errors.Report(exception, $"plug-in '{pluginId}': {message}", notifyUser: false);

        private void Write(string level, string message)
            => diagnosticLog.Write(
                new PluginLogEntryException($"[{level}] plug-in '{pluginId}': {message}"),
                "plug-in SDK log");
    }

    private sealed class Clock(IClock clock) : IPluginClock
    {
        public DateTimeOffset UtcNow => clock.UtcNow;
    }

    private sealed class PackageAssetHost(string packagePath) : IPluginPackageAssetCapability
    {
        private readonly string _root = Path.GetFullPath(packagePath);

        public bool Exists(string relativePath)
        {
            var path = Resolve(relativePath);
            return File.Exists(path);
        }

        public ValueTask<Stream?> OpenReadAsync(string relativePath, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var path = Resolve(relativePath);
            return ValueTask.FromResult<Stream?>(File.Exists(path)
                ? new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024,
                    FileOptions.Asynchronous | FileOptions.SequentialScan)
                : null);
        }

        public IReadOnlyList<string> EnumerateFiles(string relativeDirectory)
        {
            var directory = Resolve(relativeDirectory);
            if (!Directory.Exists(directory)) return [];
            return Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
                .Select(path => Path.GetRelativePath(_root, path)
                    .Replace(Path.DirectorySeparatorChar, '/'))
                .OrderBy(path => path, StringComparer.Ordinal)
                .ToArray();
        }

        private string Resolve(string relativePath)
        {
            if (string.IsNullOrWhiteSpace(relativePath) || Path.IsPathRooted(relativePath))
                throw new ArgumentException("Package asset paths must be relative.", nameof(relativePath));
            var full = Path.GetFullPath(Path.Combine(_root, relativePath));
            var root = _root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            var comparison = OperatingSystem.IsWindows()
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;
            if (!full.StartsWith(root, comparison))
                throw new ArgumentException("Package asset paths cannot escape the plugin package.", nameof(relativePath));
            return full;
        }
    }

    private sealed class PluginLogEntryException(string message) : Exception(message);
}
