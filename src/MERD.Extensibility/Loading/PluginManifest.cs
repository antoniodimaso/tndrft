using System.Text.Json.Serialization;
using MERD.Extensibility.Contracts;
using MERD.Plugin.SDK;

namespace MERD.Extensibility.Loading;

public sealed class PluginManifest
{
    public const int CurrentManifestVersion = 1;

    public int ManifestVersion { get; set; } = CurrentManifestVersion;
    public int SdkMajorVersion { get; set; }
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Author { get; set; } = string.Empty;
    public string Version { get; set; } = "1.0.0";
    [JsonPropertyName("minimumMerdVersion")]
    public string MinimumHostVersion { get; set; } = "0.4.0";
    public string Origin { get; set; } = "external";
    public ProjectPackageManifestEntryPoint EntryPoint { get; set; } = new();
    public string? Description { get; set; }
    public List<string> Capabilities { get; set; } = [];
    public List<ProjectPackageManifestEditorExtension> EditorExtensions { get; set; } = [];

    [JsonIgnore]
    public PluginMetadata Metadata
        => new(Id, Name, Author, ParseVersion(Version, "plug-in"), Description);

    [JsonIgnore]
    public PluginOrigin ParsedOrigin
        => Origin.Trim().ToLowerInvariant() switch
        {
            "native" => PluginOrigin.Native,
            "external" => PluginOrigin.External,
            _ => throw new InvalidDataException($"Plug-in '{Id}' has invalid origin '{Origin}'.")
        };

    public void Validate(string pluginDirectory, PluginOrigin expectedOrigin)
    {
        EntryPoint ??= new ProjectPackageManifestEntryPoint();
        Capabilities ??= [];
        EditorExtensions ??= [];
        if (ManifestVersion != CurrentManifestVersion)
        {
            throw new InvalidDataException($"Unsupported plug-in manifest version {ManifestVersion}.");
        }
        if (SdkMajorVersion != PluginSdkContract.MajorVersion)
        {
            throw new InvalidDataException(
                $"Plug-in '{Id}' targets SDK major {SdkMajorVersion}; this host requires SDK major {PluginSdkContract.MajorVersion}.");
        }
        Metadata.Validate();
        if (ParsedOrigin != expectedOrigin)
        {
            throw new InvalidDataException(
                $"Plug-in '{Id}' declares origin '{Origin}' but is installed in the {expectedOrigin.ToString().ToLowerInvariant()} plug-in location.");
        }
        _ = ParseVersion(MinimumHostVersion, "minimum host");
        if (string.IsNullOrWhiteSpace(EntryPoint.Assembly) || string.IsNullOrWhiteSpace(EntryPoint.Type))
        {
            throw new InvalidDataException($"Plug-in '{Id}' must define entryPoint.assembly and entryPoint.type.");
        }
        _ = ResolveContainedPath(pluginDirectory, EntryPoint.Assembly);
        if (Capabilities.Count == 0 || Capabilities.Any(capability => !ExternalIdentifierPolicy.IsValid(capability)))
        {
            throw new InvalidDataException($"Plug-in '{Id}' must declare valid capabilities.");
        }
        if (Capabilities.Distinct(StringComparer.Ordinal).Count() != Capabilities.Count)
        {
            throw new InvalidDataException($"Plug-in '{Id}' declares duplicate capabilities.");
        }
        foreach (var extension in EditorExtensions) extension.Validate(pluginDirectory, Id);
    }

    public bool IsCompatibleWithHost(System.Version applicationVersion)
        => applicationVersion >= ParseVersion(MinimumHostVersion, "minimum host");

    public static string ResolveContainedPath(string root, string relativePath)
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

    private static System.Version ParseVersion(string? value, string label)
        => !string.IsNullOrWhiteSpace(value)
           && System.Version.TryParse(value.Split('-', 2)[0], out var version)
            ? version
            : throw new InvalidDataException($"Invalid {label} version '{value}'.");
}

public sealed class ProjectPackageManifestEntryPoint
{
    public string Assembly { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
}

public sealed class ProjectPackageManifestEditorExtension
{
    public string Id { get; set; } = string.Empty;
    public string Script { get; set; } = string.Empty;
    public string? Style { get; set; }
    public int Order { get; set; }

    internal void Validate(string pluginDirectory, string pluginId)
    {
        if (!ExternalIdentifierPolicy.IsValid(Id))
        {
            throw new InvalidDataException($"Plug-in '{pluginId}' has an invalid editor extension identifier '{Id}'.");
        }
        _ = PluginManifest.ResolveContainedPath(pluginDirectory, Script);
        if (!string.IsNullOrWhiteSpace(Style))
        {
            _ = PluginManifest.ResolveContainedPath(pluginDirectory, Style);
        }
    }
}
