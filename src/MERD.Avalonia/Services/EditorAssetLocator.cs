namespace MERD.Avalonia.Services;

public static class EditorAssetLocator
{
    public static Uri GetEditorUri()
        => GetWebAssetUri("index.html", "The bundled Tiptap editor was not found.");

    public static Uri GetLecternUri()
        => GetWebAssetUri("lectern.html", "The bundled Lectern viewer was not found.");

    private static Uri GetWebAssetUri(string fileName, string message)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "editor", fileName);
        if (!File.Exists(path))
        {
            throw new FileNotFoundException(
                $"{message} Run the frontend build before starting MERD.",
                path);
        }

        return new Uri(path, UriKind.Absolute);
    }
}
