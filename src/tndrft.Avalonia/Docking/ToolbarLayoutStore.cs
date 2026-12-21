using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using tndrft.Application.Abstractions;
using tndrft.Extensibility.Contracts;

namespace tndrft.Avalonia.Docking;

public sealed record ToolbarLayoutState(int SchemaVersion, ImmutableArray<string> GroupOrder)
{
    public const int CurrentSchemaVersion = 1;
}

public sealed class ToolbarLayoutPersistenceException : IOException
{
    public ToolbarLayoutPersistenceException(string message) : base(message) { }
    public ToolbarLayoutPersistenceException(string message, Exception innerException)
        : base(message, innerException) { }
}

public interface IToolbarLayoutStore : IDisposable
{
    Task<ToolbarLayoutState?> LoadAsync(CancellationToken cancellationToken = default);
    Task SaveAsync(ToolbarLayoutState state, CancellationToken cancellationToken = default);
    Task<string?> ArchiveAndSaveAsync(
        ToolbarLayoutState state,
        CancellationToken cancellationToken = default);
}

public sealed class ToolbarLayoutStore : IToolbarLayoutStore
{
    private const int MaximumGroupCount = 1024;
    private const long MaximumFileSize = 256L * 1024L;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        AllowTrailingCommas = false,
        ReadCommentHandling = JsonCommentHandling.Disallow,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    private readonly string _path;
    private readonly IClock _clock;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public ToolbarLayoutStore(string path, IClock clock)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        _path = System.IO.Path.GetFullPath(path);
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    public string Path => _path;

    public async Task<ToolbarLayoutState?> LoadAsync(CancellationToken cancellationToken = default)
    {
        if (!File.Exists(_path)) return null;
        var info = new FileInfo(_path);
        if (info.Length <= 0 || info.Length > MaximumFileSize)
            throw new ToolbarLayoutPersistenceException($"Toolbar layout '{_path}' has an invalid size.");

        try
        {
            var json = await File.ReadAllTextAsync(_path, cancellationToken).ConfigureAwait(false);
            var state = JsonSerializer.Deserialize<ToolbarLayoutState>(json, JsonOptions);
            Validate(state);
            return state;
        }
        catch (Exception exception) when (exception is IOException
            or UnauthorizedAccessException
            or JsonException
            or InvalidDataException)
        {
            throw new ToolbarLayoutPersistenceException($"Toolbar layout '{_path}' is invalid or unreadable.", exception);
        }
    }

    public async Task SaveAsync(ToolbarLayoutState state, CancellationToken cancellationToken = default)
    {
        Validate(state);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try { await SaveCoreAsync(state, cancellationToken).ConfigureAwait(false); }
        finally { _gate.Release(); }
    }

    public async Task<string?> ArchiveAndSaveAsync(
        ToolbarLayoutState state,
        CancellationToken cancellationToken = default)
    {
        Validate(state);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        string? archivePath = null;
        try
        {
            if (File.Exists(_path))
            {
                archivePath = CreateArchivePath();
                File.Move(_path, archivePath);
            }

            try
            {
                await SaveCoreAsync(state, cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                if (archivePath is not null && !File.Exists(_path)) File.Move(archivePath, _path);
                throw;
            }
            return archivePath;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new ToolbarLayoutPersistenceException(
                $"Toolbar layout '{_path}' could not be archived and reset.", exception);
        }
        finally { _gate.Release(); }
    }

    private async Task SaveCoreAsync(ToolbarLayoutState state, CancellationToken cancellationToken)
    {
        var directory = System.IO.Path.GetDirectoryName(_path);
        if (string.IsNullOrWhiteSpace(directory))
            throw new ToolbarLayoutPersistenceException("The toolbar layout path has no parent directory.");
        var temporaryPath = _path + $".{Guid.NewGuid():N}.tmp";
        try
        {
            Directory.CreateDirectory(directory);
            await File.WriteAllTextAsync(
                temporaryPath,
                JsonSerializer.Serialize(state, JsonOptions),
                cancellationToken).ConfigureAwait(false);
            File.Move(temporaryPath, _path, overwrite: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new ToolbarLayoutPersistenceException($"Toolbar layout '{_path}' could not be saved.", exception);
        }
        finally
        {
            if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
        }
    }

    private string CreateArchivePath()
    {
        var directory = System.IO.Path.GetDirectoryName(_path)
            ?? throw new ToolbarLayoutPersistenceException("The toolbar layout path has no parent directory.");
        var stem = System.IO.Path.GetFileNameWithoutExtension(_path);
        var extension = System.IO.Path.GetExtension(_path);
        var timestamp = _clock.UtcNow.ToString("yyyyMMdd-HHmmss-fffffff", System.Globalization.CultureInfo.InvariantCulture);
        var candidate = System.IO.Path.Combine(directory, $"{stem}.archive-{timestamp}{extension}");
        return File.Exists(candidate)
            ? System.IO.Path.Combine(directory, $"{stem}.archive-{timestamp}-{Guid.NewGuid():N}{extension}")
            : candidate;
    }

    private static void Validate(ToolbarLayoutState? state)
    {
        if (state is null
            || state.SchemaVersion != ToolbarLayoutState.CurrentSchemaVersion
            || state.GroupOrder.IsDefault
            || state.GroupOrder.Length > MaximumGroupCount
            || state.GroupOrder.Any(id => !ExternalIdentifierPolicy.IsValid(id))
            || state.GroupOrder.Distinct(StringComparer.Ordinal).Count() != state.GroupOrder.Length)
        {
            throw new InvalidDataException("Toolbar layout state is invalid.");
        }
    }

    public void Dispose() => _gate.Dispose();
}
