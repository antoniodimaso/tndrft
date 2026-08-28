# MERD Plugin SDK 2.1

SDK 2.1 adds an optional lazy document capability. It is additive: a plug-in
compiled against SDK 2.0 keeps using `Documents.GetSnapshotAsync()` and does not
need to implement or reference the new API.

```csharp
var lazy = context.LazyDocuments;
if (lazy is null) return;

var outline = await lazy.GetOutlineAsync(cancellationToken);
foreach (var node in outline.Nodes)
{
    if (node.Kind != PluginDocumentNodeKind.Page) continue;
    var page = await lazy.GetPageAsync(node.NodeId, cancellationToken);
    if (page is null) continue;

    // Results are immutable and carry the revision they were read from.
    if (!PluginDocumentRevision.IsCurrent(page.Revision, outline.Revision))
        continue;
    ConsumePluginContent(page.Page.PluginContents);
}
```

`GetOutlineAsync` returns hierarchy and page identifiers without exposing page
payloads. `GetPageAsync` returns one page and its inline annotations. Both
methods accept cancellation and every result carries the document revision.
Plug-ins must treat a result as a snapshot: if a later event reports another
revision, discard the old result and read again.

The capability is deliberately separate from the existing full-snapshot
contract. Plug-ins must not access SQLite, the `.merd` file, append-only
records, or any other internal storage detail.
