using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using MERD.Application.Abstractions;
using MERD.Domain;
using MERD.Domain.Assets;
using MERD.Domain.Blocks;
using MERD.Domain.Documents;
using MERD.Kernel;
using Microsoft.Data.Sqlite;

namespace MERD.Infrastructure.Storage;

/// <summary>
/// The v11 relational workspace. Page payloads are kept in page rows so that a
/// future page-level writer can update one page without rewriting the project.
/// The normalized index tables are deliberately kept alongside the opaque JSON
/// fields used for plugin data and extension data.
/// </summary>
internal static class SqliteProjectDatabase
{
    private const int SchemaVersion = 1;
    private static readonly JsonSerializerOptions Json = JsonConfiguration.Create(indented: false);

    public static async Task CreateOrReplaceAsync(
        string databasePath,
        DocumentProject project,
        long revision,
        string assetsDirectory,
        IPluginSearchTextProvider? searchTextProvider = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        ArgumentNullException.ThrowIfNull(project);
        await MaterializeAssetsAsync(project, assetsDirectory, cancellationToken).ConfigureAwait(false);
        await Task.Run(() =>
        {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(databasePath))!);
        Directory.CreateDirectory(assetsDirectory);
        if (File.Exists(databasePath)) File.Delete(databasePath);

        using var connection = Open(databasePath, readOnly: false);
        EnsureSchema(connection);
        using var transaction = connection.BeginTransaction();
        InsertProject(connection, transaction, project, revision, assetsDirectory, searchTextProvider);
        transaction.Commit();
        Checkpoint(connection);
        }, cancellationToken).ConfigureAwait(false);
    }

    public static async Task ReplaceProjectAsync(
        string databasePath,
        DocumentProject project,
        long revision,
        string assetsDirectory,
        IPluginSearchTextProvider? searchTextProvider = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(project);
        await MaterializeAssetsAsync(project, assetsDirectory, cancellationToken).ConfigureAwait(false);
        await Task.Run(() =>
        {
        using var connection = Open(databasePath, readOnly: false);
        EnsureSchema(connection);
        using var transaction = connection.BeginTransaction();
        ClearProject(connection, transaction);
        InsertProject(connection, transaction, project, revision, assetsDirectory, searchTextProvider);
        transaction.Commit();
        Checkpoint(connection);
        }, cancellationToken).ConfigureAwait(false);
    }

    public static void UpdatePage(
        string databasePath,
        DocumentProject project,
        long revision,
        Guid pageContentId,
        IPluginSearchTextProvider? searchTextProvider = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        var page = project.Document.Traverse()
            .Select(node => node.Page)
            .FirstOrDefault(candidate => candidate?.Id == pageContentId)
            ?? throw new InvalidDataException($"The changed page '{pageContentId:D}' is not present in the project.");

        using var connection = Open(databasePath, readOnly: false);
        EnsureSchema(connection);
        using var transaction = connection.BeginTransaction();
        var persistence = PersistenceProjectV10Mapper.FromDomain(page);
        Execute(connection, transaction,
            "UPDATE pages SET settings_json = $settings, blocks_json = $blocks, extension_json = $extension WHERE id = $id;",
            ("$id", page.Id.ToString("D")), ("$settings", Serialize(persistence.Settings)),
            ("$blocks", Serialize(persistence.Blocks)),
            ("$extension", (object?)SerializeExtensionData(persistence.ExtensionData) ?? DBNull.Value));

        Execute(connection, transaction, "DELETE FROM blocks WHERE page_id = $page;",
            ("$page", page.Id.ToString("D")));
        for (var index = 0; index < page.Blocks.Length; index++)
        {
            var block = page.Blocks[index];
            Execute(connection, transaction,
                "INSERT INTO blocks(id, page_id, position, kind, plain_text) VALUES ($id, $page, $position, $kind, $text);",
                ("$id", block.Id.ToString("D")), ("$page", page.Id.ToString("D")), ("$position", index),
                ("$kind", block switch
                {
                    ParagraphBlock => 0,
                    ListBlock => 1,
                    HorizontalRuleBlock => 2,
                    PluginBlock => 3,
                    _ => -1
                }), ("$text", GetPlainText(block, searchTextProvider)));
        }

        Execute(connection, transaction,
            "DELETE FROM search_index WHERE kind = 'page' AND entity_id = $id;",
            ("$id", page.Id.ToString("D")));
        var text = string.Join(Environment.NewLine, page.Blocks.Select(block => GetPlainText(block, searchTextProvider)));
        if (!string.IsNullOrWhiteSpace(text))
        {
            Execute(connection, transaction,
                "INSERT INTO search_index(kind, entity_id, text) VALUES ('page', $id, $text);",
                ("$id", page.Id.ToString("D")), ("$text", text));
        }

        Execute(connection, transaction,
            "UPDATE project_metadata SET modified_utc = $modified, revision = $revision WHERE singleton = 1;",
            ("$modified", project.Document.ModifiedUtc.ToString("O")), ("$revision", revision));
        transaction.Commit();
        Checkpoint(connection);
    }

    public static DocumentProject Load(
        string databasePath,
        string assetsDirectory,
        Func<AssetCatalogRow, IAssetContent>? assetFactory = null)
    {
        using var connection = Open(databasePath, readOnly: true);

        var metadata = ReadMetadata(connection);
        var pages = ReadPages(connection);
        var nodes = ReadNodes(connection, pages);
        var states = ReadJsonRows<PersistencePluginStateV10>(connection, "plugin_states", "position");
        var quarantine = ReadJsonRows<PersistenceQuarantineV10>(connection, "quarantine", "position");
        var document = PersistenceProjectV10Mapper.ToDomain(new PersistenceProjectV10
        {
            Id = metadata.Id,
            Title = metadata.Title,
            CreatedUtc = metadata.CreatedUtc,
            ModifiedUtc = metadata.ModifiedUtc,
            Settings = Deserialize<PersistenceDocumentSettingsV10>(metadata.SettingsJson, "document settings"),
            PluginStates = states,
            PluginQuarantine = quarantine,
            LastActivePageNodeId = metadata.LastActivePageNodeId,
            Nodes = nodes,
            ExtensionData = DeserializeExtensionData(metadata.ExtensionJson)
        });

        var assets = ReadAssets(connection)
            .Select(row => ProjectAsset.FromContent(
                row.Id,
                row.FileName,
                row.MediaType,
                assetFactory?.Invoke(row) ?? new FileAssetContent(
                    Path.Combine(assetsDirectory, row.RelativePath.Replace('/', Path.DirectorySeparatorChar)),
                    row.Length,
                    new ContentHash(row.Sha256))))
            .ToImmutableDictionary(asset => asset.Id);
        return DocumentProject.Rehydrate(document, assets.Values);
    }

    public static PageContent? LoadPage(string databasePath, Guid pageNodeId)
    {
        using var connection = Open(databasePath, readOnly: true);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT id, settings_json, blocks_json, extension_json FROM pages WHERE node_id = $node;";
        command.Parameters.AddWithValue("$node", pageNodeId.ToString("D"));
        using var reader = command.ExecuteReader();
        if (!reader.Read()) return null;
        return PersistenceProjectV10Mapper.ToDomain(new PersistencePageV10
        {
            Id = Guid.Parse(reader.GetString(0)),
            Settings = Deserialize<PersistencePageSettingsV10>(reader.GetString(1), "page settings"),
            Blocks = Deserialize<List<PersistenceBlockV10>>(reader.GetString(2), "page blocks"),
            ExtensionData = DeserializeExtensionData(reader.IsDBNull(3) ? null : reader.GetString(3))
        });
    }

    public static void Backup(string sourceDatabasePath, string destinationDatabasePath)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(destinationDatabasePath))!);
        if (File.Exists(destinationDatabasePath)) File.Delete(destinationDatabasePath);
        using var source = Open(sourceDatabasePath, readOnly: false);
        using var destination = Open(destinationDatabasePath, readOnly: false);
        source.BackupDatabase(destination);
        Checkpoint(destination);
    }

    public static long ReadRevision(string databasePath)
    {
        using var connection = Open(databasePath, readOnly: true);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT revision FROM project_metadata WHERE singleton = 1;";
        return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    private static SqliteConnection Open(string path, bool readOnly)
    {
        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = readOnly ? SqliteOpenMode.ReadOnly : SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared,
            Pooling = false
        };
        var connection = new SqliteConnection(builder.ToString());
        connection.Open();
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "PRAGMA foreign_keys = ON;";
            command.ExecuteNonQuery();
        }
        if (!readOnly)
        {
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA journal_mode = WAL; PRAGMA synchronous = FULL;";
            command.ExecuteNonQuery();
        }
        return connection;
    }

    private static void EnsureSchema(SqliteConnection connection)
    {
        using (var versionCommand = connection.CreateCommand())
        {
            versionCommand.CommandText = "PRAGMA user_version;";
            var version = Convert.ToInt32(versionCommand.ExecuteScalar(), CultureInfo.InvariantCulture);
            if (version > SchemaVersion)
                throw new InvalidDataException($"The v11 SQLite schema version {version} is newer than the supported version {SchemaVersion}.");
        }
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS project_metadata (
                singleton INTEGER PRIMARY KEY CHECK (singleton = 1),
                document_id TEXT NOT NULL,
                title TEXT NOT NULL,
                created_utc TEXT NOT NULL,
                modified_utc TEXT NOT NULL,
                settings_json TEXT NOT NULL,
                last_active_page_id TEXT NULL,
                extension_json TEXT NULL,
                revision INTEGER NOT NULL
            );
            CREATE TABLE IF NOT EXISTS nodes (
                id TEXT PRIMARY KEY,
                kind INTEGER NOT NULL,
                title TEXT NOT NULL,
                parent_id TEXT NULL REFERENCES nodes(id),
                position INTEGER NOT NULL,
                extension_json TEXT NULL
            );
            CREATE INDEX IF NOT EXISTS ix_nodes_parent_position ON nodes(parent_id, position);
            CREATE TABLE IF NOT EXISTS pages (
                id TEXT PRIMARY KEY,
                node_id TEXT NOT NULL UNIQUE REFERENCES nodes(id),
                position INTEGER NOT NULL,
                settings_json TEXT NOT NULL,
                blocks_json TEXT NOT NULL,
                extension_json TEXT NULL
            );
            CREATE TABLE IF NOT EXISTS blocks (
                id TEXT PRIMARY KEY,
                page_id TEXT NOT NULL REFERENCES pages(id),
                position INTEGER NOT NULL,
                kind INTEGER NOT NULL,
                plain_text TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS ix_blocks_page_position ON blocks(page_id, position);
            CREATE TABLE IF NOT EXISTS plugin_states (
                position INTEGER PRIMARY KEY,
                id TEXT NOT NULL,
                json TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS quarantine (
                position INTEGER PRIMARY KEY,
                id TEXT NOT NULL UNIQUE,
                json TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS asset_catalog (
                id TEXT PRIMARY KEY,
                sha256 TEXT NOT NULL,
                file_name TEXT NOT NULL,
                media_type TEXT NOT NULL,
                length INTEGER NOT NULL,
                relative_path TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS ix_asset_catalog_hash ON asset_catalog(sha256);
            CREATE TABLE IF NOT EXISTS ui_state (
                key TEXT PRIMARY KEY,
                value TEXT NULL
            );
            CREATE VIRTUAL TABLE IF NOT EXISTS search_index USING fts5(
                kind UNINDEXED,
                entity_id UNINDEXED,
                text,
                tokenize = 'unicode61'
            );
            PRAGMA user_version = 1;
            """;
        command.ExecuteNonQuery();
    }

    private static void ClearProject(SqliteConnection connection, SqliteTransaction transaction)
    {
        foreach (var table in new[] { "search_index", "ui_state", "asset_catalog", "quarantine", "plugin_states", "blocks", "pages", "nodes", "project_metadata" })
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = $"DELETE FROM {table};";
            command.ExecuteNonQuery();
        }
    }

    private static void InsertProject(
        SqliteConnection connection,
        SqliteTransaction transaction,
        DocumentProject project,
        long revision,
        string assetsDirectory,
        IPluginSearchTextProvider? searchTextProvider)
    {
        var dto = PersistenceProjectV10Mapper.FromDomain(project.Document);
        Execute(connection, transaction,
            "INSERT INTO project_metadata(singleton, document_id, title, created_utc, modified_utc, settings_json, last_active_page_id, extension_json, revision) VALUES (1, $id, $title, $created, $modified, $settings, $active, $extension, $revision);",
            ("$id", dto.Id.ToString("D")), ("$title", dto.Title),
            ("$created", dto.CreatedUtc.ToString("O")), ("$modified", dto.ModifiedUtc.ToString("O")),
            ("$settings", Serialize(dto.Settings)), ("$active", (object?)dto.LastActivePageNodeId?.ToString("D") ?? DBNull.Value),
            ("$extension", (object?)SerializeExtensionData(dto.ExtensionData) ?? DBNull.Value), ("$revision", revision));

        InsertStates(connection, transaction, dto.PluginStates);
        InsertQuarantine(connection, transaction, dto.PluginQuarantine);

        var roots = dto.Nodes;
        for (var index = 0; index < roots.Count; index++)
            InsertNode(connection, transaction, roots[index], null, index, project, assetsDirectory);

        var seenHashes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var asset in project.Assets.Values.OrderBy(value => value.Id))
        {
            var hash = asset.Sha256.ToLowerInvariant();
            var relativePath = AssetRelativePath(hash);
            if (seenHashes.Add(hash))
            {
                var fullPath = Path.Combine(assetsDirectory, relativePath.Replace('/', Path.DirectorySeparatorChar));
                ValidateMaterializedAsset(fullPath, asset);
            }
            Execute(connection, transaction,
                "INSERT INTO asset_catalog(id, sha256, file_name, media_type, length, relative_path) VALUES ($id, $hash, $name, $media, $length, $path);",
                ("$id", asset.Id.ToString("D")), ("$hash", hash), ("$name", Path.GetFileName(asset.FileName)),
                ("$media", asset.MediaType), ("$length", asset.Length), ("$path", relativePath));
        }

        Execute(connection, transaction, "INSERT INTO ui_state(key, value) VALUES ('active-page', $value);",
            ("$value", (object?)dto.LastActivePageNodeId?.ToString("D") ?? DBNull.Value));
        InsertSearchIndex(connection, transaction, project, searchTextProvider);
    }

    private static async Task MaterializeAssetsAsync(
        DocumentProject project,
        string assetsDirectory,
        CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(assetsDirectory);
        foreach (var asset in project.Assets.Values
                     .GroupBy(value => value.Sha256, StringComparer.OrdinalIgnoreCase)
                     .Select(group => group.First()))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var fullPath = Path.Combine(
                assetsDirectory,
                AssetRelativePath(asset.Sha256.ToLowerInvariant())
                    .Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
            if (!File.Exists(fullPath))
            {
                var temporaryPath = fullPath + $".{Guid.NewGuid():N}.tmp";
                try
                {
                    await using var source = await asset.Content.OpenReadAsync(cancellationToken).ConfigureAwait(false);
                    await using var destination = new FileStream(
                        temporaryPath,
                        FileMode.CreateNew,
                        FileAccess.Write,
                        FileShare.None,
                        81920,
                        FileOptions.Asynchronous | FileOptions.SequentialScan | FileOptions.WriteThrough);
                    await source.CopyToAsync(destination, cancellationToken).ConfigureAwait(false);
                    await destination.FlushAsync(cancellationToken).ConfigureAwait(false);
                    destination.Flush(flushToDisk: true);
                    File.Move(temporaryPath, fullPath);
                }
                finally
                {
                    if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
                }
            }
            ValidateMaterializedAsset(fullPath, asset);
        }
    }

    private static void InsertNode(
        SqliteConnection connection,
        SqliteTransaction transaction,
        PersistenceNodeV10 node,
        Guid? parentId,
        int position,
        DocumentProject project,
        string assetsDirectory)
    {
        Execute(connection, transaction,
            "INSERT INTO nodes(id, kind, title, parent_id, position, extension_json) VALUES ($id, $kind, $title, $parent, $position, $extension);",
            ("$id", node.Id.ToString("D")), ("$kind", (int)node.Kind), ("$title", node.Title),
            ("$parent", (object?)parentId?.ToString("D") ?? DBNull.Value), ("$position", position),
            ("$extension", (object?)SerializeExtensionData(node.ExtensionData) ?? DBNull.Value));
        if (node.Page is { } page)
        {
            Execute(connection, transaction,
                "INSERT INTO pages(id, node_id, position, settings_json, blocks_json, extension_json) VALUES ($id, $node, 0, $settings, $blocks, $extension);",
                ("$id", page.Id.ToString("D")), ("$node", node.Id.ToString("D")),
                ("$settings", Serialize(page.Settings)), ("$blocks", Serialize(page.Blocks)),
                ("$extension", (object?)SerializeExtensionData(page.ExtensionData) ?? DBNull.Value));
            for (var index = 0; index < page.Blocks.Count; index++)
            {
                var block = page.Blocks[index];
                Execute(connection, transaction,
                    "INSERT INTO blocks(id, page_id, position, kind, plain_text) VALUES ($id, $page, $position, $kind, $text);",
                    ("$id", block.Id.ToString("D")), ("$page", page.Id.ToString("D")), ("$position", index),
                    ("$kind", block switch
                    {
                        PersistenceParagraphV10 => 0,
                        PersistenceListV10 => 1,
                        PersistenceRuleV10 => 2,
                        PersistencePluginBlockV10 => 3,
                        _ => -1
                    }), ("$text", GetPlainText(block)));
            }
        }
        for (var index = 0; index < node.Children.Count; index++)
            InsertNode(connection, transaction, node.Children[index], node.Id, index, project, assetsDirectory);
    }

    private static void InsertStates(SqliteConnection connection, SqliteTransaction transaction, IEnumerable<PersistencePluginStateV10> states)
    {
        var position = 0;
        foreach (var state in states)
        {
            Execute(connection, transaction, "INSERT INTO plugin_states(position, id, json) VALUES ($position, $id, $json);",
                ("$position", position++), ("$id", $"{state.PluginId}:{state.TypeId}"), ("$json", Serialize(state)));
        }
    }

    private static void InsertQuarantine(SqliteConnection connection, SqliteTransaction transaction, IEnumerable<PersistenceQuarantineV10> entries)
    {
        var position = 0;
        foreach (var entry in entries)
        {
            Execute(connection, transaction, "INSERT INTO quarantine(position, id, json) VALUES ($position, $id, $json);",
                ("$position", position++), ("$id", entry.Id.ToString("D")), ("$json", Serialize(entry)));
        }
    }

    private static void InsertSearchIndex(SqliteConnection connection, SqliteTransaction transaction, DocumentProject project, IPluginSearchTextProvider? searchTextProvider)
    {
        foreach (var node in project.Document.Traverse())
        {
            if (!string.IsNullOrWhiteSpace(node.Title))
                Execute(connection, transaction, "INSERT INTO search_index(kind, entity_id, text) VALUES ('title', $id, $text);",
                    ("$id", node.Id.ToString("D")), ("$text", node.Title));
            if (node.Page is not { } page) continue;
            var text = string.Join(Environment.NewLine, page.Blocks.Select(block => GetPlainText(block, searchTextProvider)));
            if (!string.IsNullOrWhiteSpace(text))
                Execute(connection, transaction, "INSERT INTO search_index(kind, entity_id, text) VALUES ('page', $id, $text);",
                    ("$id", page.Id.ToString("D")), ("$text", text));
        }
    }

    private static List<PersistenceNodeV10> ReadNodes(SqliteConnection connection, Dictionary<Guid, PersistencePageV10> pages)
    {
        var records = new List<NodeRow>();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT id, kind, title, parent_id, position, extension_json FROM nodes ORDER BY CASE WHEN parent_id IS NULL THEN 0 ELSE 1 END, parent_id, position;";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            records.Add(new NodeRow(
                Guid.Parse(reader.GetString(0)),
                (DocumentNodeKind)reader.GetInt32(1),
                reader.GetString(2),
                reader.IsDBNull(3) ? null : Guid.Parse(reader.GetString(3)),
                reader.GetInt32(4),
                DeserializeExtensionData(reader.IsDBNull(5) ? null : reader.GetString(5))));
        }

        var map = records.ToDictionary(row => row.Id, row => new PersistenceNodeV10
        {
            Id = row.Id, Kind = row.Kind, Title = row.Title, ExtensionData = row.ExtensionData,
            Page = pages.TryGetValue(row.Id, out var page) ? page : null
        });
        var roots = new List<PersistenceNodeV10>();
        foreach (var row in records.OrderBy(row => row.ParentId is null ? Guid.Empty : row.ParentId.Value).ThenBy(row => row.Position))
        {
            var node = map[row.Id];
            if (row.ParentId is null) roots.Add(node);
            else if (!map.TryGetValue(row.ParentId.Value, out var parent)) throw new InvalidDataException("The v11 database contains a node with a missing parent.");
            else parent.Children.Add(node);
        }
        return roots;
    }

    private static Dictionary<Guid, PersistencePageV10> ReadPages(SqliteConnection connection)
    {
        var result = new Dictionary<Guid, PersistencePageV10>();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT node_id, id, settings_json, blocks_json, extension_json FROM pages ORDER BY position;";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            var nodeId = Guid.Parse(reader.GetString(0));
            result[nodeId] = new PersistencePageV10
            {
                Id = Guid.Parse(reader.GetString(1)),
                Settings = Deserialize<PersistencePageSettingsV10>(reader.GetString(2), "page settings"),
                Blocks = Deserialize<List<PersistenceBlockV10>>(reader.GetString(3), "page blocks"),
                ExtensionData = DeserializeExtensionData(reader.IsDBNull(4) ? null : reader.GetString(4))
            };
        }
        return result;
    }

    private static List<T> ReadJsonRows<T>(SqliteConnection connection, string table, string orderColumn)
    {
        var result = new List<T>();
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT json FROM {table} ORDER BY {orderColumn};";
        using var reader = command.ExecuteReader();
        while (reader.Read()) result.Add(Deserialize<T>(reader.GetString(0), table));
        return result;
    }

    private static List<AssetCatalogRow> ReadAssets(SqliteConnection connection)
    {
        var result = new List<AssetCatalogRow>();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT id, sha256, file_name, media_type, length, relative_path FROM asset_catalog ORDER BY id;";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            result.Add(new AssetCatalogRow(
                Guid.Parse(reader.GetString(0)), reader.GetString(1), reader.GetString(2),
                reader.GetString(3), reader.GetInt64(4), reader.GetString(5)));
        }
        return result;
    }

    private static MetadataRow ReadMetadata(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT document_id, title, created_utc, modified_utc, settings_json, last_active_page_id, extension_json FROM project_metadata WHERE singleton = 1;";
        using var reader = command.ExecuteReader();
        if (!reader.Read()) throw new InvalidDataException("The v11 database has no project metadata.");
        return new MetadataRow(
            Guid.Parse(reader.GetString(0)), reader.GetString(1), DateTimeOffset.Parse(reader.GetString(2), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
            DateTimeOffset.Parse(reader.GetString(3), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind), reader.GetString(4),
            reader.IsDBNull(5) ? null : Guid.Parse(reader.GetString(5)),
            reader.IsDBNull(6) ? null : reader.GetString(6));
    }

    private static void Execute(
        SqliteConnection connection,
        SqliteTransaction transaction,
        string sql,
        params (string Name, object Value)[] values)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        foreach (var (name, value) in values) command.Parameters.AddWithValue(name, value);
        command.ExecuteNonQuery();
    }

    private static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Json);

    private static T Deserialize<T>(string value, string label)
    {
        try
        {
            return JsonSerializer.Deserialize<T>(value, Json)
                ?? throw new InvalidDataException($"Invalid v11 {label} JSON.");
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"Invalid v11 {label} JSON.", exception);
        }
    }

    private static string? SerializeExtensionData(Dictionary<string, JsonElement>? value)
        => value is null ? null : Serialize(value);

    private static Dictionary<string, JsonElement>? DeserializeExtensionData(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : Deserialize<Dictionary<string, JsonElement>>(value, "extension data");

    private static string GetPlainText(PersistenceBlockV10 block) => block switch
    {
        PersistenceParagraphV10 paragraph => string.Concat(paragraph.Runs.Select(run => run.PluginContent?.Fallback?.PlainText ?? run.Text)),
        PersistenceListV10 list => string.Join(Environment.NewLine, list.Items.Select(item => string.Concat(item.Runs.Select(run => run.PluginContent?.Fallback?.PlainText ?? run.Text)))),
        PersistencePluginBlockV10 plugin => plugin.Fallback?.PlainText ?? plugin.Fallback?.Label ?? $"[{plugin.PluginId}:{plugin.TypeId}]",
        PersistenceRuleV10 => string.Empty,
        _ => string.Empty
    };

    private static string GetPlainText(DocumentBlock block, IPluginSearchTextProvider? searchTextProvider) => block switch
    {
        ParagraphBlock paragraph => string.Concat(paragraph.Runs.Select(run => GetPlainText(run, searchTextProvider))),
        ListBlock list => string.Join(Environment.NewLine, list.Items.Select(item => string.Concat(item.Runs.Select(run => GetPlainText(run, searchTextProvider))))),
        PluginBlock plugin => GetBlockSearchText(searchTextProvider, plugin)
            ?? plugin.RecoveryRepresentation?.PlainText ?? plugin.RecoveryRepresentation?.Label ?? $"[{plugin.PluginId}:{plugin.TypeId}]",
        _ => string.Empty
    };

    private static string GetPlainText(InlineRun run, IPluginSearchTextProvider? searchTextProvider)
        => run.PluginContent is { } content
            ? GetInlineSearchText(searchTextProvider, content)
                ?? content.RecoveryRepresentation?.PlainText ?? content.RecoveryRepresentation?.Label ?? $"[{content.PluginId}:{content.TypeId}]"
            : run.Text;

    private static string? GetBlockSearchText(IPluginSearchTextProvider? provider, PluginBlock block)
        => provider is null ? null : InvokeSearchProvider(
            () => provider.GetBlockText(block.PluginId, block.TypeId, block.SchemaVersion, block.Data));

    private static string? GetInlineSearchText(IPluginSearchTextProvider? provider, PluginInlineContent content)
        => provider is null ? null : InvokeSearchProvider(
            () => provider.GetInlineText(content.PluginId, content.TypeId, content.SchemaVersion, content.Data));

    private static string? InvokeSearchProvider(Func<string?> callback)
    {
        try { return callback(); }
        catch (Exception exception) when (exception is not OutOfMemoryException and not StackOverflowException and not AccessViolationException)
        {
            return null;
        }
    }

    private static void ValidateMaterializedAsset(string path, ProjectAsset asset)
    {
        var info = new FileInfo(path);
        if (info.Length != asset.Length)
            throw new InvalidDataException($"Asset '{asset.FileName}' has an inconsistent length in the working copy.");
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, FileOptions.SequentialScan);
        using var hash = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
        var buffer = new byte[64 * 1024];
        while (true)
        {
            var read = stream.Read(buffer, 0, buffer.Length);
            if (read == 0) break;
            hash.AppendData(buffer, 0, read);
        }
        var actual = new ContentHash(Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant());
        if (!string.Equals(actual.Value, asset.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"Asset '{asset.FileName}' failed SHA-256 validation in the working copy.");
    }

    private static string AssetRelativePath(string hash)
        => $"sha256/{hash[..2]}/{hash}";

    private static void Checkpoint(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
        command.ExecuteNonQuery();
    }

    internal sealed record AssetCatalogRow(Guid Id, string Sha256, string FileName, string MediaType, long Length, string RelativePath);
    private sealed record MetadataRow(Guid Id, string Title, DateTimeOffset CreatedUtc, DateTimeOffset ModifiedUtc, string SettingsJson, Guid? LastActivePageNodeId, string? ExtensionJson);
    private sealed record NodeRow(Guid Id, DocumentNodeKind Kind, string Title, Guid? ParentId, int Position, Dictionary<string, JsonElement>? ExtensionData);
}

internal sealed class FileAssetContent(string path, long length, ContentHash hash) : IAssetContent
{
    public long Length { get; } = length;
    public ContentHash Hash { get; } = hash;
    public ReadOnlyMemory<byte>? TryGetMemory() => null;

    public ValueTask<Stream> OpenReadAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult<Stream>(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan));
    }
}
