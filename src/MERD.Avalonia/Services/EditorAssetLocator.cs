using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MERD.Application.Abstractions;
using MERD.Extensibility.Registry;
using MERD.UI.Contracts;

namespace MERD.Avalonia.Services;

public sealed class EditorAssetLocator(IAppPaths paths, IClock clock, IErrorHandler? errors = null) : IEmbeddedWebAssetProvider
{
    public Uri GetEditorUri(IReadOnlyMerdPluginRegistry plugins)
    {
        ArgumentNullException.ThrowIfNull(plugins);
        var sourceDirectory = GetEditorDirectory();
        var hasMappedContent = plugins.DocumentBlocks.Any(item =>
                item.Contribution.ToEditorNode is not null || item.Contribution.ToEditorNodeWithContext is not null)
            || plugins.InlineContents.Any(item =>
                item.Contribution.ToEditorNode is not null || item.Contribution.ToEditorNodeWithContext is not null);
        if (plugins.EditorExtensions.Count == 0 && !hasMappedContent)
        {
            return RequireFile(sourceDirectory, "index.html", "The bundled Tiptap editor was not found.");
        }

        var runtimeDirectory = CreateRuntimeEditorDirectory(sourceDirectory, plugins);
        return RequireFile(runtimeDirectory, "index.html", "The runtime Tiptap editor could not be prepared.");
    }

    public Uri GetLecternUri()
        => RequireFile(GetEditorDirectory(), "lectern.html", "The bundled Lectern viewer was not found.");

    private static string GetEditorDirectory()
    {
        var directory = Path.Combine(AppContext.BaseDirectory, "editor");
        if (!Directory.Exists(directory))
        {
            throw new DirectoryNotFoundException("The bundled editor directory was not found. Run the frontend build before starting MERD.");
        }
        return directory;
    }

    private string CreateRuntimeEditorDirectory(string sourceDirectory, IReadOnlyMerdPluginRegistry plugins)
    {
        var blockNodeTypes = plugins.DocumentBlocks
            .Select(item => item.Contribution.EditorNodeType)
            .Where(type => !string.IsNullOrWhiteSpace(type))
            .Select(type => type!)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(type => type, StringComparer.Ordinal)
            .ToArray();
        var inlineNodeTypes = plugins.InlineContents
            .Select(item => item.Contribution.EditorNodeType)
            .Where(type => !string.IsNullOrWhiteSpace(type))
            .Select(type => type!)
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
            AppendSignature(signatureHash, nodeType);
        }
        foreach (var item in plugins.EditorExtensions)
        {
            AppendSignature(signatureHash, item.Owner.Id);
            AppendSignature(signatureHash, item.Contribution.Id);
            AppendSignature(signatureHash, item.Contribution.Order.ToString(System.Globalization.CultureInfo.InvariantCulture));
            AppendFile(signatureHash, item.Contribution.ScriptPath);
            if (!string.IsNullOrWhiteSpace(item.Contribution.StylePath))
            {
                AppendFile(signatureHash, item.Contribution.StylePath);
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
        CopyDirectory(sourceDirectory, temporary);

        var extensionDirectory = Path.Combine(temporary, "plugins");
        Directory.CreateDirectory(extensionDirectory);
        File.WriteAllText(
            Path.Combine(extensionDirectory, "bootstrap.js"),
            "window.merdEditorPlugins = window.merdEditorPlugins || [];\n" +
            "window.__merdPluginBlockNodeTypes = " + JsonSerializer.Serialize(blockNodeTypes) + ";\n" +
            "window.__merdPluginInlineNodeTypes = " + JsonSerializer.Serialize(inlineNodeTypes) + ";\n" +
            "window.__merdPluginNodeTypes = " + JsonSerializer.Serialize(pluginNodeTypes) + ";\n" +
            "window.__merdPluginBootstrapErrors = window.__merdPluginBootstrapErrors || [];\n" +
            "window.__merdQueuedPluginMessages = window.__merdQueuedPluginMessages || [];\n" +
            "window.merdPluginApi = window.merdPluginApi || { send: function (pluginId, messageType, data) { window.__merdQueuedPluginMessages.push({ pluginId: pluginId, messageType: messageType, data: data }); } };\n" +
            "window.addEventListener('error', function (event) { if ((event.filename || '').includes('/plugins/')) window.__merdPluginBootstrapErrors.push({ message: event.message, filename: event.filename, line: event.lineno, column: event.colno }); });\n",
            Encoding.UTF8);

        var scriptTags = new StringBuilder("  <script src=\"plugins/bootstrap.js\"></script>\n");
        var styleTags = new StringBuilder();
        foreach (var registered in plugins.EditorExtensions)
        {
            var identity = registered.Owner.Id + "\0" + registered.Contribution.Id;
            var identityHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)))[..12];
            var safeName = SanitizeFileName(registered.Owner.Id + "." + registered.Contribution.Id) + "." + identityHash;
            var scriptName = safeName + ".js";
            File.Copy(registered.Contribution.ScriptPath, Path.Combine(extensionDirectory, scriptName), overwrite: true);
            scriptTags.Append("  <script src=\"plugins/").Append(scriptName).Append("\"></script>\n");

            if (!string.IsNullOrWhiteSpace(registered.Contribution.StylePath))
            {
                var styleName = safeName + ".css";
                File.Copy(registered.Contribution.StylePath, Path.Combine(extensionDirectory, styleName), overwrite: true);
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
        try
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
        catch (Exception exception) when (ExceptionPolicy.IsRecoverable(exception))
        {
            errors?.Report(exception, "clean the editor runtime cache", notifyUser: false);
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

    private static void CopyDirectory(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var file in Directory.EnumerateFiles(source))
        {
            File.Copy(file, Path.Combine(destination, Path.GetFileName(file)), overwrite: true);
        }
        foreach (var directory in Directory.EnumerateDirectories(source))
        {
            CopyDirectory(directory, Path.Combine(destination, Path.GetFileName(directory)));
        }
    }

    private static string SanitizeFileName(string value)
        => string.Concat(value.Select(character => char.IsLetterOrDigit(character) || character is '.' or '-' or '_' ? character : '_'));

    private static Uri RequireFile(string directory, string fileName, string message)
    {
        var path = Path.Combine(directory, fileName);
        if (!File.Exists(path))
        {
            throw new FileNotFoundException($"{message} Run the frontend build before starting MERD.", path);
        }
        return new Uri(path, UriKind.Absolute);
    }
}
