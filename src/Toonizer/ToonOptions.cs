namespace Toonizer;

/// <summary>
/// Supported TOON delimiter declarations.
/// </summary>
public enum ToonDelimiter
{
    /// <summary>Comma (default) delimiter.</summary>
    Comma,
    /// <summary>Horizontal tab delimiter.</summary>
    Tab,
    /// <summary>Pipe delimiter.</summary>
    Pipe,
}

/// <summary>
/// Controls encoder key-folding behavior.
/// </summary>
public enum KeyFoldingMode
{
    /// <summary>Disable folding entirely.</summary>
    Off,
    /// <summary>Enable safe folding using IdentifierSegment rules.</summary>
    Safe,
}

/// <summary>
/// Controls decoder dotted-key expansion behavior.
/// </summary>
public enum PathExpansionMode
{
    /// <summary>Disable expansion; dotted keys remain literal.</summary>
    Off,
    /// <summary>Expand dotted keys that meet IdentifierSegment rules.</summary>
    Safe,
}

/// <summary>
/// Configures encoder behavior such as indentation, delimiter selection, and key folding.
/// </summary>
public sealed class ToonEncodeOptions
{
    /// <summary>
    /// Number of spaces per indentation level. Must be positive.
    /// </summary>
    public int Indent { get; set; } = 2;

    /// <summary>
    /// Controls both the document delimiter and the default active delimiter used for new array scopes.
    /// </summary>
    public ToonDelimiter Delimiter { get; set; } = ToonDelimiter.Comma;

    /// <summary>
    /// Enables safe key folding when set to <see cref="KeyFoldingMode.Safe"/>.
    /// </summary>
    public KeyFoldingMode KeyFolding { get; set; } = KeyFoldingMode.Off;

    /// <summary>
    /// Maximum number of segments to fold when <see cref="KeyFolding"/> is <see cref="KeyFoldingMode.Safe"/>.
    /// Infinity behaviour is represented by <see cref="int.MaxValue"/>.
    /// Values less than 2 effectively disable folding.
    /// </summary>
    public int FlattenDepth { get; set; } = int.MaxValue;

    internal ToonEncodeOptions Clone() => new()
    {
        Indent = Indent,
        Delimiter = Delimiter,
        KeyFolding = KeyFolding,
        FlattenDepth = FlattenDepth,
    };
}

/// <summary>
/// Configures decoder behavior including indentation, strict validation, and path expansion.
/// </summary>
public sealed class ToonDecodeOptions
{
    /// <summary>
    /// Number of spaces per indentation level. Must be positive.
    /// </summary>
    public int Indent { get; set; } = 2;

    /// <summary>
    /// Enables strict structural validation when true.
    /// </summary>
    public bool Strict { get; set; } = true;

    /// <summary>
    /// Controls dotted-key expansion when decoding.
    /// </summary>
    public PathExpansionMode ExpandPaths { get; set; } = PathExpansionMode.Off;

    internal ToonDecodeOptions Clone() => new()
    {
        Indent = Indent,
        Strict = Strict,
        ExpandPaths = ExpandPaths,
    };
}

internal static class ToonDelimiterExtensions
{
    public static char ToSymbol(this ToonDelimiter delimiter) => delimiter switch
    {
        ToonDelimiter.Comma => ',',
        ToonDelimiter.Tab => '\t',
        ToonDelimiter.Pipe => '|',
        _ => ',',
    };

    public static string ToBracketSuffix(this ToonDelimiter delimiter) => delimiter switch
    {
        ToonDelimiter.Comma => string.Empty,
        ToonDelimiter.Tab => "\t",
        ToonDelimiter.Pipe => "|",
        _ => string.Empty,
    };
}
