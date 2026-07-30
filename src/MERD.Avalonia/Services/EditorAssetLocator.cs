namespace MERD.Avalonia.Services;

public static class EditorAssetLocator
{
    public static Uri GetEditorUri()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "editor", "index.html");
        if (!File.Exists(path))
        {
            throw new FileNotFoundException(
                "The bundled Tiptap editor was not found. Run the frontend build before starting MERD.",
                path);
        }
        return new Uri(path, UriKind.Absolute);
    }
}
