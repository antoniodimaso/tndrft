namespace MERD.Extensibility.Contracts;

public sealed record MerdPluginMetadata(
    string Id,
    string Name,
    string Author,
    Version Version,
    string? Description = null)
{
    public void Validate()
    {
        if (!MerdIdentifiers.IsValid(Id) && !MerdIdentifiers.IsLegacyValid(Id))
        {
            throw new InvalidDataException($"Invalid plug-in identifier '{Id}'.");
        }
        if (string.IsNullOrWhiteSpace(Name))
        {
            throw new InvalidDataException($"Plug-in '{Id}' has no display name.");
        }
        if (string.IsNullOrWhiteSpace(Author))
        {
            throw new InvalidDataException($"Plug-in '{Id}' has no author.");
        }
        if (Version is null || Version.Major < 0)
        {
            throw new InvalidDataException($"Plug-in '{Id}' has an invalid version.");
        }
        if (Name.Length > 160 || Author.Length > 160 || Description is { Length: > 2000 })
        {
            throw new InvalidDataException($"Plug-in '{Id}' metadata exceeds the allowed length.");
        }
    }
}

public static class MerdIdentifiers
{
    public static bool IsValid(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 160 || !char.IsLetterOrDigit(value[0]))
        {
            return false;
        }
        return value.All(character => char.IsLetterOrDigit(character) || character is '.' or '-' or '_');
    }

    public static bool IsLegacyValid(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 160 || !char.IsLetterOrDigit(value[0]))
        {
            return false;
        }
        return value.All(character => char.IsLetterOrDigit(character) || character is '.' or '-' or '_' or ':');
    }
}
