using System.Text;
using Xunit;

namespace tndrft.ArchitectureChecks;

public sealed partial class ArchitectureComplianceTests
{
    private static readonly string[] TextExtensions =
        [".cs", ".ts", ".js", ".json", ".axaml", ".css", ".html", ".md"];

    [Fact]
    public void TrackedSourceTextIsValidUtf8WithoutMojibakeMarkers()
    {
        var strictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
        var root = FindRepositoryRoot();
        var files = Directory.EnumerateFiles(Path.Combine(root, "src"), "*", SearchOption.AllDirectories)
            .Where(path => TextExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
            .Where(path => !path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                .Any(segment => segment is "bin" or "obj" or "node_modules" or "dist"));

        foreach (var path in files)
        {
            var text = strictUtf8.GetString(File.ReadAllBytes(path));
            Xunit.Assert.DoesNotContain('\uFFFD', text);
            Xunit.Assert.DoesNotContain("â€", text, StringComparison.Ordinal);
            Xunit.Assert.DoesNotContain("âœ", text, StringComparison.Ordinal);
            Xunit.Assert.DoesNotContain("Ã", text, StringComparison.Ordinal);
        }
    }
}
