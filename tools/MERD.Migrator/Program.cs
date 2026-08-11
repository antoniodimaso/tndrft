using System.Text.Json;
using MERD.Infrastructure.Storage;

var arguments = args.ToList();
var analysisOnly = arguments.Remove("--analyze");
if (arguments.Count == 0)
{
    Console.Error.WriteLine("Usage: MERD.Migrator [--analyze] <file-or-directory> [...]");
    return 2;
}

var paths = arguments.SelectMany(Expand).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
var migrator = new MerdArchiveMigrator();
var results = new List<MerdMigrationResult>();
foreach (var path in paths)
{
    var result = analysisOnly
        ? await migrator.AnalyzeAsync(path)
        : await migrator.ConvertAsync(path);
    results.Add(result);
}

Console.WriteLine(JsonSerializer.Serialize(results, new JsonSerializerOptions { WriteIndented = true }));
return results.All(result => result.Succeeded) ? 0 : 1;

static IEnumerable<string> Expand(string value)
{
    var fullPath = Path.GetFullPath(value);
    if (File.Exists(fullPath))
    {
        if (string.Equals(Path.GetExtension(fullPath), ".merd", StringComparison.OrdinalIgnoreCase))
            yield return fullPath;
        yield break;
    }

    if (!Directory.Exists(fullPath))
    {
        yield return fullPath;
        yield break;
    }

    foreach (var path in Directory.EnumerateFiles(fullPath, "*.merd", SearchOption.AllDirectories))
        yield return path;
}
