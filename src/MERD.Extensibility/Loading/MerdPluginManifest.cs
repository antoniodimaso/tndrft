using System.Text.Json.Serialization;
using MERD.Extensibility.Contracts;

namespace MERD.Extensibility.Loading;

public sealed class MerdPluginManifest
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Author { get; set; } = string.Empty;
    public string Version { get; set; } = "1.0.0";
    public string MerdVersion { get; set; } = ">=0.4.0";
    public string EntryAssembly { get; set; } = string.Empty;
    public string? EntryType { get; set; }
    public string? Description { get; set; }
    public bool Enabled { get; set; } = true;
    public List<MerdManifestEditorExtension> EditorExtensions { get; set; } = [];

    [JsonIgnore]
    public MerdPluginMetadata Metadata
        => new(Id, Name, Author, ParseVersion(Version, "plug-in"), Description);

    public void Validate(string pluginDirectory, Version applicationVersion)
    {
        EditorExtensions ??= [];
        Metadata.Validate();
        if (!MerdVersionRange.IsCompatible(MerdVersion, applicationVersion))
        {
            throw new InvalidDataException($"Plug-in '{Id}' requires MERD {MerdVersion}; installed version is {applicationVersion}.");
        }

        if (string.IsNullOrWhiteSpace(EntryAssembly))
        {
            throw new InvalidDataException($"Plug-in '{Id}' does not define entryAssembly.");
        }

        _ = ResolveContainedPath(pluginDirectory, EntryAssembly);
        foreach (var extension in EditorExtensions)
        {
            extension.Validate(pluginDirectory, Id);
        }
    }

    internal static string ResolveContainedPath(string root, string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath) || Path.IsPathRooted(relativePath))
        {
            throw new InvalidDataException($"Invalid plug-in path '{relativePath}'.");
        }

        var rootPath = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (Directory.Exists(rootPath) && File.GetAttributes(rootPath).HasFlag(FileAttributes.ReparsePoint))
        {
            throw new InvalidDataException("Plug-in package directories cannot be symbolic links or reparse points.");
        }
        var fullRoot = rootPath + Path.DirectorySeparatorChar;
        var fullPath = Path.GetFullPath(Path.Combine(rootPath, relativePath));
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!fullPath.StartsWith(fullRoot, comparison))
        {
            throw new InvalidDataException($"Plug-in path escapes its package: '{relativePath}'.");
        }

        var cursor = rootPath;
        foreach (var segment in Path.GetRelativePath(rootPath, fullPath)
                     .Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries))
        {
            cursor = Path.Combine(cursor, segment);
            if ((File.Exists(cursor) || Directory.Exists(cursor))
                && File.GetAttributes(cursor).HasFlag(FileAttributes.ReparsePoint))
            {
                throw new InvalidDataException($"Plug-in path uses a symbolic link or reparse point: '{relativePath}'.");
            }
        }
        return fullPath;
    }

    private static Version ParseVersion(string? value, string label)
        => !string.IsNullOrWhiteSpace(value) && Version.TryParse(value.Split('-', 2)[0], out var version)
            ? version
            : throw new InvalidDataException($"Invalid {label} version '{value}'.");
}

public sealed class MerdManifestEditorExtension
{
    public string Id { get; set; } = string.Empty;
    public string Script { get; set; } = string.Empty;
    public string? Style { get; set; }
    public int Order { get; set; }

    internal void Validate(string pluginDirectory, string pluginId)
    {
        if (!MerdIdentifiers.IsValid(Id))
        {
            throw new InvalidDataException($"Plug-in '{pluginId}' has an invalid editor extension identifier '{Id}'.");
        }
        _ = MerdPluginManifest.ResolveContainedPath(pluginDirectory, Script);
        if (!string.IsNullOrWhiteSpace(Style))
        {
            _ = MerdPluginManifest.ResolveContainedPath(pluginDirectory, Style);
        }
    }
}

internal static class MerdVersionRange
{
    public static bool IsCompatible(string? expression, Version current)
    {
        if (string.IsNullOrWhiteSpace(expression) || expression == "*")
        {
            return true;
        }

        foreach (var clause in expression.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!Evaluate(clause, current))
            {
                return false;
            }
        }
        return true;
    }

    private static bool Evaluate(string clause, Version current)
    {
        var operation = clause.StartsWith(">=", StringComparison.Ordinal) ? ">="
            : clause.StartsWith("<=", StringComparison.Ordinal) ? "<="
            : clause.StartsWith('>') ? ">"
            : clause.StartsWith('<') ? "<"
            : clause.StartsWith('=') ? "="
            : "=";
        var prefixLength = operation == "=" && clause[0] != '=' ? 0 : operation.Length;
        var versionText = clause[prefixLength..];
        if (!Version.TryParse(versionText.Split('-', 2)[0], out var expected))
        {
            throw new InvalidDataException($"Invalid MERD version range '{clause}'.");
        }

        var comparison = current.CompareTo(expected);
        return operation switch
        {
            ">=" => comparison >= 0,
            "<=" => comparison <= 0,
            ">" => comparison > 0,
            "<" => comparison < 0,
            _ => comparison == 0
        };
    }
}
