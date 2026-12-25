using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using tndrft.Application.Abstractions;
using tndrft.Extensibility.Registry;
using tndrft.UI.Contracts;

namespace tndrft.Avalonia.Services;

public sealed class EditorAssetLocator(IAppPaths paths, IClock clock) : IEmbeddedWebAssetProvider
{
    internal static EditorPluginAssets DescribePlugins(IReadOnlyPluginRegistry plugins)
        => new(
            plugins.DocumentBlocks
                .Select(item => item.Contribution.EditorNodeType)
                .Where(type => !string.IsNullOrWhiteSpace(type))
                .Select(type => type!)
                .Distinct(StringComparer.Ordinal)
                .ToArray(),
            plugins.InlineContents
                .Select(item => item.Contribution.EditorNodeType)
                .Where(type => !string.IsNullOrWhiteSpace(type))
                .Select(type => type!)
                .Distinct(StringComparer.Ordinal)
                .ToArray(),
            plugins.EditorExtensions.Select(item => new EditorExtensionAsset(
                item.Owner.Id,
                item.Contribution.Id,
                item.Contribution.Order,
                item.Contribution.ScriptPath,
                item.Contribution.StylePath)).ToArray(),
            plugins.DocumentBlocks.Any(item => item.Contribution.ToEditorNode is not null
                || item.Contribution.ToEditorNodeWithContext is not null)
            || plugins.InlineContents.Any(item => item.Contribution.ToEditorNode is not null
                || item.Contribution.ToEditorNodeWithContext is not null));

    public Task<Uri> GetEditorUriAsync(
        EditorPluginAssets plugins,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plugins);
        return Task.Run(() => GetEditorUriCore(plugins, cancellationToken), cancellationToken);
    }

    private Uri GetEditorUriCore(EditorPluginAssets plugins, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var sourceDirectory = GetEditorDirectory();
        if (plugins.Extensions.Count == 0 && !plugins.HasMappedContent)
        {
            return RequireFile(sourceDirectory, "index.html", "The bundled Tiptap editor was not found.");
        }

        var runtimeDirectory = CreateRuntimeEditorDirectory(sourceDirectory, plugins, cancellationToken);
        return RequireFile(runtimeDirectory, "index.html", "The runtime Tiptap editor could not be prepared.");
    }

    private static string GetEditorDirectory()
    {
        var directory = Path.Combine(AppContext.BaseDirectory, "editor");
        if (!Directory.Exists(directory))
        {
            throw new DirectoryNotFoundException("The bundled editor directory was not found. Run the frontend build before starting Typendraft.");
        }
        return directory;
    }

    private string CreateRuntimeEditorDirectory(
        string sourceDirectory,
        EditorPluginAssets plugins,
        CancellationToken cancellationToken)
    {
        var blockNodeTypes = plugins.BlockNodeTypes
            .Distinct(StringComparer.Ordinal)
            .OrderBy(type => type, StringComparer.Ordinal)
            .ToArray();
        var inlineNodeTypes = plugins.InlineNodeTypes
            .Distinct(StringComparer.Ordinal)
            .OrderBy(type => type, StringComparer.Ordinal)
            .ToArray();
        var pluginNodeTypes = blockNodeTypes.Concat(inlineNodeTypes).Distinct(StringComparer.Ordinal).ToArray();

        using var signatureHash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        AppendSignature(signatureHash, typeof(EditorAssetLocator).Assembly.GetName().Version?.ToString() ?? "0.0.0");
        AppendFile(signatureHash, Path.Combine(sourceDirectory, "index.html"));
        AppendFile(signatureHash, Path.Combine(sourceDirectory, "editor.js"));
        AppendFile(signatureHash, Path.Combine(sourceDirectory, "editor.css"));
        foreach (var nodeType in pluginNodeTypes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            AppendSignature(signatureHash, nodeType);
        }
        foreach (var item in plugins.Extensions)
        {
            cancellationToken.ThrowIfCancellationRequested();
            AppendSignature(signatureHash, item.PluginId);
            AppendSignature(signatureHash, item.ContributionId);
            AppendSignature(signatureHash, item.Order.ToString(System.Globalization.CultureInfo.InvariantCulture));
            AppendFile(signatureHash, item.ScriptPath);
            if (!string.IsNullOrWhiteSpace(item.StylePath))
            {
                AppendFile(signatureHash, item.StylePath);
            }
        }
        var hash = Convert.ToHexString(signatureHash.GetHashAndReset())[..16];
        var runtimeRoot = Path.Combine(paths.CacheDirectory, "EditorRuntime");
        var root = Path.Combine(runtimeRoot, hash);
        var marker = Path.Combine(root, ".complete");
        if (File.Exists(marker))
        {
            Directory.SetLastWriteTimeUtc(root, clock.UtcNow.UtcDateTime);
            CleanupRuntimeVersions(runtimeRoot, root);
            return root;
        }
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }

        var temporary = root + "." + Guid.NewGuid().ToString("N") + ".tmp";
        if (Directory.Exists(temporary))
        {
            Directory.Delete(temporary, recursive: true);
        }
        CopyDirectory(sourceDirectory, temporary, cancellationToken);

        var extensionDirectory = Path.Combine(temporary, "plugins");
        Directory.CreateDirectory(extensionDirectory);
        File.WriteAllText(
            Path.Combine(extensionDirectory, "bootstrap.js"),
            "window.editorPlugins = window.editorPlugins || [];\n" +
            "window.__editorPluginBlockNodeTypes = " + JsonSerializer.Serialize(blockNodeTypes) + ";\n" +
            "window.__editorPluginInlineNodeTypes = " + JsonSerializer.Serialize(inlineNodeTypes) + ";\n" +
            "window.__editorPluginNodeTypes = " + JsonSerializer.Serialize(pluginNodeTypes) + ";\n" +
            "window.__editorPluginBootstrapErrors = window.__editorPluginBootstrapErrors || [];\n" +
            "window.__editorQueuedPluginMessages = window.__editorQueuedPluginMessages || [];\n" +
            "window.editorPluginApi = window.editorPluginApi || { send: function (pluginId, messageType, data) { window.__editorQueuedPluginMessages.push({ pluginId: pluginId, messageType: messageType, data: data }); } };\n" +
            "window.addEventListener('error', function (event) { if ((event.filename || '').includes('/plugins/')) window.__editorPluginBootstrapErrors.push({ message: event.message, filename: event.filename, line: event.lineno, column: event.colno }); });\n",
            Encoding.UTF8);

        var scriptTags = new StringBuilder("  <script src=\"plugins/bootstrap.js\"></script>\n");
        var styleTags = new StringBuilder();
        foreach (var registered in plugins.Extensions)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var identity = registered.PluginId + "\0" + registered.ContributionId;
            var identityHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)))[..12];
            var safeName = SanitizeFileName(registered.PluginId + "." + registered.ContributionId) + "." + identityHash;
            var scriptName = safeName + ".js";
            File.Copy(registered.ScriptPath, Path.Combine(extensionDirectory, scriptName), overwrite: true);
            scriptTags.Append("  <script src=\"plugins/").Append(scriptName).Append("\"></script>\n");

            if (!string.IsNullOrWhiteSpace(registered.StylePath))
            {
                var styleName = safeName + ".css";
                File.Copy(registered.StylePath, Path.Combine(extensionDirectory, styleName), overwrite: true);
                styleTags.Append("  <link rel=\"stylesheet\" href=\"plugins/").Append(styleName).Append("\" />\n");
            }
        }

        var indexPath = Path.Combine(temporary, "index.html");
        var index = File.ReadAllText(indexPath, Encoding.UTF8);
        index = ReplaceRequired(
            index,
            "  <link rel=\"stylesheet\" href=\"editor.css\" />",
            "  <link rel=\"stylesheet\" href=\"editor.css\" />\n" + styleTags);
        index = ReplaceRequired(
            index,
            "  <script src=\"editor.js\"></script>",
            scriptTags + "  <script src=\"editor.js\"></script>");
        File.WriteAllText(indexPath, index, Encoding.UTF8);
        File.WriteAllText(Path.Combine(temporary, ".complete"), hash, Encoding.UTF8);

        Directory.CreateDirectory(Path.GetDirectoryName(root)!);
        try
        {
            Directory.Move(temporary, root);
        }
        catch (IOException) when (File.Exists(marker))
        {
            Directory.Delete(temporary, recursive: true);
        }
        CleanupRuntimeVersions(runtimeRoot, root);
        return root;
    }

    private void CleanupRuntimeVersions(string runtimeRoot, string activePath)
    {
        if (!Directory.Exists(runtimeRoot)) return;
        var active = Path.GetFullPath(activePath);
        var stale = Directory.EnumerateDirectories(runtimeRoot)
            .Select(path => new DirectoryInfo(path))
            .Where(directory => !string.Equals(directory.FullName, active, PathComparison))
            .OrderByDescending(directory => directory.LastWriteTimeUtc)
            .Skip(1)
            .ToArray();
        foreach (var directory in stale) directory.Delete(recursive: true);

        var cutoff = clock.UtcNow.UtcDateTime.AddDays(-1);
        foreach (var temporary in Directory.EnumerateDirectories(runtimeRoot, "*.tmp", SearchOption.TopDirectoryOnly)
                     .Select(path => new DirectoryInfo(path))
                     .Where(directory => directory.LastWriteTimeUtc < cutoff))
        {
            temporary.Delete(recursive: true);
        }
    }

    private static StringComparison PathComparison
        => OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private static void AppendSignature(IncrementalHash hash, string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        hash.AppendData(BitConverter.GetBytes(bytes.Length));
        hash.AppendData(bytes);
    }

    private static void AppendFile(IncrementalHash hash, string path)
    {
        if (!File.Exists(path))
        {
            throw new FileNotFoundException("A registered editor extension file is missing.", path);
        }

        AppendSignature(hash, Path.GetFileName(path));
        using var stream = File.OpenRead(path);
        var buffer = new byte[64 * 1024];
        while (true)
        {
            var read = stream.Read(buffer, 0, buffer.Length);
            if (read == 0)
            {
                break;
            }
            hash.AppendData(buffer, 0, read);
        }
    }

    private static string ReplaceRequired(string source, string marker, string replacement)
    {
        if (!source.Contains(marker, StringComparison.Ordinal))
        {
            throw new InvalidDataException($"Editor bootstrap marker was not found: {marker}");
        }
        return source.Replace(marker, replacement, StringComparison.Ordinal);
    }

    private static void CopyDirectory(string source, string destination, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(destination);
        foreach (var file in Directory.EnumerateFiles(source))
        {
            cancellationToken.ThrowIfCancellationRequested();
            File.Copy(file, Path.Combine(destination, Path.GetFileName(file)), overwrite: true);
        }
        foreach (var directory in Directory.EnumerateDirectories(source))
        {
            CopyDirectory(directory, Path.Combine(destination, Path.GetFileName(directory)), cancellationToken);
        }
    }

    private static string SanitizeFileName(string value)
        => string.Concat(value.Select(character => char.IsLetterOrDigit(character) || character is '.' or '-' or '_' ? character : '_'));

    private static Uri RequireFile(string directory, string fileName, string message)
    {
        var path = Path.Combine(directory, fileName);
        if (!File.Exists(path))
        {
            throw new FileNotFoundException($"{message} Run the frontend build before starting Typendraft.", path);
        }
        return new Uri(path, UriKind.Absolute);
    }
}
