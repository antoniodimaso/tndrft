using System.Security.Cryptography;
using System.Text;
using MERD.Extensibility.Contracts;

namespace MERD.Extensibility.Loading;

internal static class ExternalPluginTrust
{
    private const int MaxFiles = 1_000;
    private const long MaxPackageBytes = 512L * 1024L * 1024L;

    public static bool Matches(MerdPluginSettings settings, string pluginId, string packagePath)
        => settings.TrustedPackageHashes.TryGetValue(pluginId, out var trustedHash)
            && string.Equals(trustedHash, ComputeHash(packagePath), StringComparison.OrdinalIgnoreCase);

    public static string ComputeHash(string packagePath)
    {
        var root = Path.GetFullPath(packagePath);
        if (!Directory.Exists(root))
        {
            throw new DirectoryNotFoundException($"Plug-in package not found: {root}");
        }
        if (File.GetAttributes(root).HasFlag(FileAttributes.ReparsePoint))
        {
            throw new InvalidDataException("External plug-in packages cannot be symbolic links or reparse points.");
        }

        var files = EnumeratePackageFiles(root);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[64 * 1024];
        long totalBytes = 0;
        foreach (var path in files)
        {
            var relative = Path.GetRelativePath(root, path).Replace('\\', '/');
            var name = Encoding.UTF8.GetBytes(relative);
            hash.AppendData(BitConverter.GetBytes(name.Length));
            hash.AppendData(name);

            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, buffer.Length, FileOptions.SequentialScan);
            totalBytes = checked(totalBytes + stream.Length);
            if (totalBytes > MaxPackageBytes)
            {
                throw new InvalidDataException("The external plug-in package is too large.");
            }
            int read;
            while ((read = stream.Read(buffer, 0, buffer.Length)) != 0)
            {
                hash.AppendData(buffer, 0, read);
            }
        }
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    public static void CopyVerifiedPackage(
        string packagePath,
        string destinationPath,
        string expectedHash,
        CancellationToken cancellationToken)
    {
        var root = Path.GetFullPath(packagePath);
        if (!Directory.Exists(root))
        {
            throw new DirectoryNotFoundException($"Plug-in package not found: {root}");
        }
        if (File.GetAttributes(root).HasFlag(FileAttributes.ReparsePoint))
        {
            throw new InvalidDataException("External plug-in packages cannot be symbolic links or reparse points.");
        }
        if (Directory.Exists(destinationPath) || File.Exists(destinationPath))
        {
            throw new IOException("The verified plug-in cache destination already exists.");
        }

        Directory.CreateDirectory(destinationPath);
        var files = EnumeratePackageFiles(root);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[64 * 1024];
        long totalBytes = 0;
        foreach (var path in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var relative = Path.GetRelativePath(root, path).Replace('\\', '/');
            var name = Encoding.UTF8.GetBytes(relative);
            hash.AppendData(BitConverter.GetBytes(name.Length));
            hash.AppendData(name);

            var destination = Path.Combine(destinationPath, relative.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            using var source = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                buffer.Length,
                FileOptions.SequentialScan);
            using var target = new FileStream(
                destination,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                buffer.Length,
                FileOptions.WriteThrough);
            totalBytes = checked(totalBytes + source.Length);
            if (totalBytes > MaxPackageBytes)
            {
                throw new InvalidDataException("The external plug-in package is too large.");
            }
            int read;
            while ((read = source.Read(buffer, 0, buffer.Length)) != 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                hash.AppendData(buffer, 0, read);
                target.Write(buffer, 0, read);
            }
            target.Flush(flushToDisk: true);
        }

        var actualHash = Convert.ToHexString(hash.GetHashAndReset());
        if (!string.Equals(actualHash, expectedHash, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("The external plug-in package changed while it was being verified.");
        }
    }

    private static string[] EnumeratePackageFiles(string root)
    {
        var files = new List<string>();
        var directories = new Stack<string>();
        directories.Push(root);
        while (directories.TryPop(out var directory))
        {
            foreach (var child in Directory.EnumerateDirectories(directory))
            {
                if (File.GetAttributes(child).HasFlag(FileAttributes.ReparsePoint))
                {
                    throw new InvalidDataException("External plug-in packages cannot contain directory links.");
                }
                directories.Push(child);
            }
            foreach (var file in Directory.EnumerateFiles(directory))
            {
                if (File.GetAttributes(file).HasFlag(FileAttributes.ReparsePoint))
                {
                    throw new InvalidDataException("External plug-in packages cannot contain file links.");
                }
                files.Add(file);
                if (files.Count > MaxFiles)
                {
                    throw new InvalidDataException("The external plug-in package contains too many files.");
                }
            }
        }
        return files.OrderBy(path => Path.GetRelativePath(root, path), StringComparer.Ordinal).ToArray();
    }
}
