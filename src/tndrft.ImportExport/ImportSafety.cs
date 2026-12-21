using System.IO.Compression;
using tndrft.Domain.Validation;

namespace tndrft.ImportExport;

internal static class ImportSafety
{
    public const long MaxTextDocumentBytes = 32L * 1024L * 1024L;
    public const long MaxContainerBytes = 512L * 1024L * 1024L;
    public const int MaxContainerEntries = 10_000;

    public static FileInfo ValidateSourceFile(string path, long maximumBytes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var file = new FileInfo(path);
        if (!file.Exists)
        {
            throw new FileNotFoundException("Import source file not found.", path);
        }
        if (file.Length > maximumBytes)
        {
            throw new InvalidDataException($"The import source exceeds the {maximumBytes}-byte limit.");
        }
        return file;
    }

    public static void ValidateZipContainer(string path)
    {
        ValidateSourceFile(path, MaxContainerBytes);
        using var archive = ZipFile.OpenRead(path);
        if (archive.Entries.Count > MaxContainerEntries)
        {
            throw new InvalidDataException("The import package contains too many entries.");
        }

        long expanded = 0;
        foreach (var entry in archive.Entries)
        {
            expanded = checked(expanded + entry.Length);
            if (expanded > MaxContainerBytes)
            {
                throw new InvalidDataException("The expanded import package is too large.");
            }
        }
    }

    public static bool TryResolveContainedFile(string baseDirectory, string reference, out string fullPath)
    {
        fullPath = string.Empty;
        if (string.IsNullOrWhiteSpace(reference)
            || Path.IsPathRooted(reference)
            || Uri.TryCreate(reference, UriKind.Absolute, out _))
        {
            return false;
        }

        try
        {
            var root = Path.GetFullPath(baseDirectory);
            var candidate = Path.GetFullPath(Path.Combine(root, reference));
            if (!IsWithin(root, candidate) || !File.Exists(candidate))
            {
                return false;
            }

            var resolved = File.ResolveLinkTarget(candidate, returnFinalTarget: true)?.FullName ?? candidate;
            if (!IsWithin(root, Path.GetFullPath(resolved)))
            {
                return false;
            }
            fullPath = candidate;
            return true;
        }
        catch (Exception exception) when (exception is ArgumentException or IOException or NotSupportedException)
        {
            return false;
        }
    }

    public static byte[] ReadStreamLimited(Stream source, long maximumBytes, CancellationToken cancellationToken)
    {
        using var output = new MemoryStream();
        var buffer = new byte[64 * 1024];
        long total = 0;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var read = source.Read(buffer, 0, buffer.Length);
            if (read == 0)
            {
                return output.ToArray();
            }
            total = checked(total + read);
            if (total > maximumBytes)
            {
                throw new InvalidDataException($"An imported asset exceeds the {maximumBytes}-byte limit.");
            }
            output.Write(buffer, 0, read);
        }
    }

    public static string DocumentTitleFromPath(string path)
    {
        var value = Path.GetFileNameWithoutExtension(path).Trim();
        if (value.Length == 0)
        {
            return "Imported document";
        }
        return value.Length <= DomainRules.MaxTitleLength
            ? value
            : value[..DomainRules.MaxTitleLength];
    }

    private static bool IsWithin(string root, string candidate)
    {
        var relative = Path.GetRelativePath(root, candidate);
        return relative != ".."
            && !relative.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
            && !Path.IsPathRooted(relative);
    }
}
