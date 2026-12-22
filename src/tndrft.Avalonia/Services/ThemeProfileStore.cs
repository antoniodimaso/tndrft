using System.Text.Json;
using System.Text.Json.Serialization;
using tndrft.Application.Abstractions;

namespace tndrft.Avalonia.Services;

public sealed record ThemeProfile(
    int SchemaVersion,
    string Id,
    string Name,
    string BaseThemeId,
    Dictionary<string, string> CoreColors,
    Dictionary<string, Dictionary<string, Dictionary<string, string>>> PluginColors);

public sealed record ThemeProfileEntry(ThemeProfile Profile, bool IsBuiltIn);
public sealed record ThemeImportResult(ThemeProfile Profile, string? MissingBaseId);

public sealed class ThemeRecoveryRequiredException(string themeId, string message, Exception? innerException = null)
    : IOException(message, innerException)
{
    public string ThemeId { get; } = themeId;
}

public sealed class ThemeProfileStore
{
    public const string ClassicId = "classic";
    public const string BlueId = "blue";
    private const int MaximumBytes = 1024 * 1024;
    private const int MaximumProfiles = 256;
    private const int MaximumPluginColors = 8192;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        MaxDepth = 16,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };
    private readonly string _directory;
    private readonly Dictionary<string, ThemeProfileEntry> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Exception> _invalidProfiles = new(StringComparer.OrdinalIgnoreCase);

    public ThemeProfileStore(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        _directory = Path.GetFullPath(directory);
        AddBuiltIn("classic.json", ClassicId);
        AddBuiltIn("blue.json", BlueId);
    }

    public IReadOnlyList<ThemeProfileEntry> Entries => _entries.Values
        .OrderBy(entry => entry.IsBuiltIn ? 0 : 1)
        .ThenBy(entry => entry.Profile.Name, StringComparer.CurrentCultureIgnoreCase)
        .ToArray();

    public ThemeProfileEntry Require(string id)
        => _entries.TryGetValue(id, out var entry)
            ? entry
            : throw new ThemeRecoveryRequiredException(id, $"Theme '{id}' is missing or damaged.",
                _invalidProfiles.TryGetValue(id, out var cause) ? cause : null);

    public bool Contains(string id) => _entries.ContainsKey(id) || _invalidProfiles.ContainsKey(id);

    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        var files = await Task.Run(() => Directory.Exists(_directory)
            ? Directory.EnumerateFiles(_directory, "*.json", SearchOption.TopDirectoryOnly)
                .Take(MaximumProfiles + 1).ToArray()
            : [], cancellationToken).ConfigureAwait(false);
        if (files.Length > MaximumProfiles)
            throw new ThemeValidationException($"More than {MaximumProfiles} personal themes are present.");
        var loaded = new Dictionary<string, ThemeProfileEntry>(StringComparer.OrdinalIgnoreCase);
        _invalidProfiles.Clear();
        foreach (var path in files)
        {
            ThemeProfile profile;
            try
            {
                profile = await ReadFileAsync(path, cancellationToken).ConfigureAwait(false);
                if (!string.Equals(Path.GetFileNameWithoutExtension(path), profile.Id, StringComparison.Ordinal))
                    throw new ThemeValidationException($"Theme file '{Path.GetFileName(path)}' has a mismatched ID.");
            }
            catch (ThemeValidationException exception)
            {
                _invalidProfiles[Path.GetFileNameWithoutExtension(path)] = exception;
                continue;
            }
            if ((_entries.TryGetValue(profile.Id, out var existingEntry) && existingEntry.IsBuiltIn)
                || !loaded.TryAdd(profile.Id, new ThemeProfileEntry(profile, false)))
                throw new ThemeValidationException($"Theme ID '{profile.Id}' is duplicated.");
        }
        bool removed;
        do
        {
            removed = false;
            foreach (var (id, entry) in loaded.ToArray())
            {
                if (_entries.TryGetValue(entry.Profile.BaseThemeId, out var builtIn) && builtIn.IsBuiltIn)
                {
                    loaded[id] = entry with { Profile = entry.Profile with { BaseThemeId = builtIn.Profile.Id } };
                    continue;
                }
                if (loaded.TryGetValue(entry.Profile.BaseThemeId, out var personal))
                {
                    loaded[id] = entry with { Profile = entry.Profile with { BaseThemeId = personal.Profile.Id } };
                    continue;
                }
                _invalidProfiles[id] = new ThemeValidationException(
                    $"Reset base '{entry.Profile.BaseThemeId}' is unavailable for theme '{id}'.");
                loaded.Remove(id);
                removed = true;
            }
        } while (removed);
        foreach (var existing in _entries.Where(pair => !pair.Value.IsBuiltIn).Select(pair => pair.Key).ToArray())
            _entries.Remove(existing);
        foreach (var pair in loaded) _entries.Add(pair.Key, pair.Value);
    }

    public ThemeProfile Duplicate(string sourceId, string name)
    {
        var source = Require(sourceId).Profile;
        var id = Guid.NewGuid().ToString("N");
        return Copy(source, id, name, sourceId);
    }

    public static ThemeProfile Copy(ThemeProfile source, string id, string name, string? baseId = null)
        => Validate(source with
        {
            Id = id,
            Name = name,
            BaseThemeId = baseId ?? source.BaseThemeId,
            CoreColors = new Dictionary<string, string>(source.CoreColors, StringComparer.Ordinal),
            PluginColors = ClonePluginColors(source.PluginColors)
        });

    public async Task<ThemeImportResult> ImportAsync(string path, CancellationToken cancellationToken = default)
    {
        var imported = await ReadFileAsync(path, cancellationToken).ConfigureAwait(false);
        var id = Contains(imported.Id) ? Guid.NewGuid().ToString("N") : imported.Id;
        var missingBaseId = _entries.ContainsKey(imported.BaseThemeId) ? null : imported.BaseThemeId;
        var baseId = missingBaseId is null ? _entries[imported.BaseThemeId].Profile.Id : ClassicId;
        var profile = Copy(imported, id, imported.Name, baseId);
        await SaveAsync(profile, cancellationToken).ConfigureAwait(false);
        return new ThemeImportResult(profile, missingBaseId);
    }

    public async Task ExportAsync(string id, string path, CancellationToken cancellationToken = default)
        => await WriteAtomicAsync(path, Require(id).Profile, cancellationToken).ConfigureAwait(false);

    public async Task SaveAsync(ThemeProfile profile, CancellationToken cancellationToken = default)
    {
        profile = Copy(Validate(profile), profile.Id, profile.Name);
        if (_entries.TryGetValue(profile.Id, out var existing) && existing.IsBuiltIn)
            throw new ThemeValidationException($"Built-in theme '{profile.Id}' is read-only.");
        if (_invalidProfiles.ContainsKey(profile.Id))
            throw new ThemeValidationException($"Damaged theme file '{profile.Id}' must be preserved.");
        if (!_entries.TryGetValue(profile.BaseThemeId, out var baseEntry))
            throw new ThemeValidationException($"Base theme '{profile.BaseThemeId}' is unavailable.");
        if (!_entries.ContainsKey(profile.Id) && _entries.Count - 2 >= MaximumProfiles)
            throw new ThemeValidationException($"At most {MaximumProfiles} personal themes are allowed.");
        profile = profile with { BaseThemeId = baseEntry.Profile.Id };
        await WriteAtomicAsync(PathFor(profile.Id), profile, cancellationToken).ConfigureAwait(false);
        _entries[profile.Id] = new ThemeProfileEntry(profile, false);
    }

    public async Task DeleteAsync(string id, CancellationToken cancellationToken = default)
    {
        var entry = Require(id);
        if (entry.IsBuiltIn) throw new ThemeValidationException($"Built-in theme '{id}' cannot be deleted.");
        var dependents = _entries.Values.Where(item => item.Profile.BaseThemeId == id && item.Profile.Id != id)
            .Select(item => item.Profile with { BaseThemeId = ClassicId }).ToArray();
        var backups = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        var changed = new List<string>();
        try
        {
            foreach (var dependent in dependents)
            {
                var path = PathFor(dependent.Id);
                backups[path] = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
                await WriteAtomicAsync(path, dependent, cancellationToken).ConfigureAwait(false);
                changed.Add(path);
            }
            var removedPath = PathFor(id);
            backups[removedPath] = await File.ReadAllBytesAsync(removedPath, cancellationToken).ConfigureAwait(false);
            await Task.Run(() => File.Delete(removedPath), cancellationToken).ConfigureAwait(false);
            changed.Add(removedPath);
        }
        catch (Exception operationFailure) when (ExceptionPolicy.IsOperational(operationFailure)
            || operationFailure is OperationCanceledException)
        {
            try
            {
                foreach (var path in changed)
                    await WriteBytesAtomicAsync(path, backups[path], CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception rollbackFailure) when (ExceptionPolicy.IsOperational(rollbackFailure))
            {
                throw new ThemeStorageException("Deleting the theme and rolling back both failed.",
                    new AggregateException(operationFailure, rollbackFailure));
            }
            throw;
        }
        foreach (var dependent in dependents) _entries[dependent.Id] = new ThemeProfileEntry(dependent, false);
        _entries.Remove(id);
    }

    public static ThemeProfile Validate(ThemeProfile? profile)
    {
        if (profile is null || profile.SchemaVersion != 1)
            throw new ThemeValidationException("Theme schema version must be 1.");
        if (!IsId(profile.Id) || !IsId(profile.BaseThemeId))
            throw new ThemeValidationException("Theme or base ID is invalid.");
        if (!string.Equals(profile.Id, ClassicId, StringComparison.OrdinalIgnoreCase)
            && string.Equals(profile.Id, profile.BaseThemeId, StringComparison.OrdinalIgnoreCase))
            throw new ThemeValidationException("A personal theme cannot use itself as its reset base.");
        if (string.IsNullOrWhiteSpace(profile.Name) || profile.Name.Length > 80)
            throw new ThemeValidationException("Theme name must contain 1–80 characters.");
        var expected = ThemePaletteResolver.ColorDefinitions.Select(item => item.Key).ToHashSet(StringComparer.Ordinal);
        if (profile.CoreColors is null || profile.CoreColors.Count != expected.Count ||
            profile.CoreColors.Keys.Any(key => !expected.Contains(key)))
            throw new ThemeValidationException("A theme must contain exactly the complete Core palette.");
        foreach (var (key, value) in profile.CoreColors)
            if (!IsHexColor(value)) throw new ThemeValidationException($"Core color '{key}' is invalid.");
        if (profile.PluginColors is null || profile.PluginColors.Count > 256)
            throw new ThemeValidationException("Plug-in palette is missing or exceeds its limit.");
        var count = 0;
        foreach (var (pluginId, surfaces) in profile.PluginColors)
        {
            if (!IsId(pluginId) || surfaces is null || surfaces.Count > 128)
                throw new ThemeValidationException($"Plug-in palette '{pluginId}' is invalid.");
            foreach (var (surfaceId, colors) in surfaces)
            {
                if (!IsId(surfaceId) || colors is null || colors.Count > 128)
                    throw new ThemeValidationException($"Plug-in surface '{pluginId}/{surfaceId}' is invalid.");
                foreach (var (slotId, color) in colors)
                {
                    if (!IsId(slotId) || !IsHexColor(color))
                        throw new ThemeValidationException($"Plug-in color '{pluginId}/{surfaceId}/{slotId}' is invalid.");
                    if (++count > MaximumPluginColors)
                        throw new ThemeValidationException("Plug-in colors exceed their limit.");
                }
            }
        }
        return profile;
    }

    public static ThemeProfile ReadBuiltIn(string fileName, string expectedId)
    {
        var assembly = typeof(ThemeProfileStore).Assembly;
        var resource = $"tndrft.Avalonia.Assets.Themes.{fileName}";
        using var stream = assembly.GetManifestResourceStream(resource)
            ?? throw new ThemeContractException($"Built-in theme asset '{resource}' is missing.");
        using var reader = new StreamReader(stream);
        var profile = Parse(reader.ReadToEnd());
        if (profile.Id != expectedId) throw new ThemeContractException($"Built-in theme asset '{resource}' has the wrong ID.");
        return profile;
    }

    private void AddBuiltIn(string fileName, string expectedId)
    {
        var profile = ReadBuiltIn(fileName, expectedId);
        _entries.Add(profile.Id, new ThemeProfileEntry(profile, true));
    }

    private static Task<ThemeProfile> ReadFileAsync(string path, CancellationToken cancellationToken)
        => Task.Run(async () =>
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            bufferSize: 8192, FileOptions.Asynchronous | FileOptions.SequentialScan);
        if (stream.Length > MaximumBytes)
            throw new ThemeValidationException("Theme file exceeds the one-megabyte limit.");
        var bytes = new byte[MaximumBytes + 1];
        var count = 0;
        while (count < bytes.Length)
        {
            var read = await stream.ReadAsync(bytes.AsMemory(count), cancellationToken).ConfigureAwait(false);
            if (read == 0) break;
            count += read;
        }
        if (count > MaximumBytes) throw new ThemeValidationException("Theme file exceeds the one-megabyte limit.");
        return Parse(System.Text.Encoding.UTF8.GetString(bytes, 0, count));
    }, cancellationToken);

    private static ThemeProfile Parse(string json)
    {
        try { return Validate(JsonSerializer.Deserialize<ThemeProfile>(json, Json)); }
        catch (JsonException exception) { throw new ThemeValidationException($"Theme JSON is invalid: {exception.Message}"); }
    }

    private static bool IsId(string? value)
        => !string.IsNullOrWhiteSpace(value) && value.Length <= 128 &&
           value.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_' or '.');

    private static bool IsHexColor(string? value)
        => value is { Length: 7 } && value[0] == '#' && value.Skip(1).All(Uri.IsHexDigit);

    private string PathFor(string id) => Path.Combine(_directory, $"{id}.json");

    private static async Task WriteAtomicAsync(string path, ThemeProfile profile, CancellationToken cancellationToken)
        => await WriteBytesAtomicAsync(path, JsonSerializer.SerializeToUtf8Bytes(profile, Json), cancellationToken).ConfigureAwait(false);

    private static async Task WriteBytesAtomicAsync(string path, byte[] bytes, CancellationToken cancellationToken)
    {
        if (bytes.Length > MaximumBytes)
            throw new ThemeValidationException("Theme file exceeds the one-megabyte limit.");
        var directory = Path.GetDirectoryName(Path.GetFullPath(path))!;
        await Task.Run(() => Directory.CreateDirectory(directory), cancellationToken).ConfigureAwait(false);
        var temporary = Path.Combine(directory, $".{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");
        try
        {
            await File.WriteAllBytesAsync(temporary, bytes, cancellationToken).ConfigureAwait(false);
            var verified = await File.ReadAllBytesAsync(temporary, cancellationToken).ConfigureAwait(false);
            if (!verified.AsSpan().SequenceEqual(bytes))
                throw new ThemeStorageException("Written theme content did not match the validated bytes.",
                    new InvalidDataException());
            await Task.Run(() => File.Move(temporary, path, overwrite: true), cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            await Task.Run(() => { if (File.Exists(temporary)) File.Delete(temporary); }, CancellationToken.None)
                .ConfigureAwait(false);
        }
    }

    private static Dictionary<string, Dictionary<string, Dictionary<string, string>>> ClonePluginColors(
        Dictionary<string, Dictionary<string, Dictionary<string, string>>> source)
        => source.ToDictionary(
            plugin => plugin.Key,
            plugin => plugin.Value.ToDictionary(
                surface => surface.Key,
                surface => new Dictionary<string, string>(surface.Value, StringComparer.Ordinal),
                StringComparer.Ordinal),
            StringComparer.Ordinal);
}
