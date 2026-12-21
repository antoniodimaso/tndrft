using System.Text.RegularExpressions;

namespace tndrft.Kernel;

public abstract partial record ValidatedIdentifier
{
    protected ValidatedIdentifier(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        if (!IdentifierPattern().IsMatch(value))
            throw new ArgumentException("The identifier must start with a letter and contain only letters, digits, '.', '_' or '-'.", nameof(value));
        Value = value;
    }
    public string Value { get; }
    public sealed override string ToString() => Value;

    [GeneratedRegex("^[A-Za-z][A-Za-z0-9._-]{0,127}$", RegexOptions.CultureInvariant)]
    private static partial Regex IdentifierPattern();
}

public sealed record PluginId : ValidatedIdentifier
{
    private PluginId(string value) : base(value) { }
    public static PluginId Parse(string value) => new(value);
}

public sealed record PluginTypeId : ValidatedIdentifier
{
    private PluginTypeId(string value) : base(value) { }
    public static PluginTypeId Parse(string value) => new(value);
}

public sealed record PluginMessageId : ValidatedIdentifier
{
    private PluginMessageId(string value) : base(value) { }
    public static PluginMessageId Parse(string value) => new(value);
}
