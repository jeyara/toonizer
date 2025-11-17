using System.Text.Json;
using System.Text.Json.Nodes;

namespace Toonizer;

/// <summary>
/// Root API surface for encoding objects into TOON and decoding TOON text.
/// </summary>
public static class Toon
{
    /// <summary>
    /// Encodes the provided CLR value into a TOON document.
    /// </summary>
    /// <param name="value">Value to serialize. Supports primitives, anonymous types, <see cref="JsonNode"/>, and POCOs.</param>
    /// <param name="options">Optional encoder configuration. Defaults are applied when null.</param>
    /// <param name="serializerOptions">Optional <see cref="JsonSerializerOptions"/> used when normalizing CLR objects to JSON nodes.</param>
    /// <returns>Serialized TOON text.</returns>
    /// <exception cref="ToonizerException">Thrown when provided options are invalid.</exception>
    public static string Encode(object? value, ToonEncodeOptions? options = null, JsonSerializerOptions? serializerOptions = null)
    {
        var normalizedOptions = NormalizeEncodeOptions(options);
        var node = ConvertToNode(value, serializerOptions);
        var encoder = new ToonEncoder(normalizedOptions);
        return encoder.Encode(node);
    }

    /// <summary>
    /// Decodes TOON text into a <see cref="JsonNode"/> graph.
    /// </summary>
    /// <param name="text">Document text. Null is treated as an empty document.</param>
    /// <param name="options">Optional decoder configuration to control indentation, strictness, and path expansion.</param>
    /// <returns>The decoded <see cref="JsonNode"/> representation.</returns>
    /// <exception cref="ToonizerException">Thrown for structural or validation errors.</exception>
    public static JsonNode? Decode(string? text, ToonDecodeOptions? options = null)
    {
        var normalizedOptions = NormalizeDecodeOptions(options);
        var decoder = new ToonDecoder(normalizedOptions);
        return decoder.Decode(text ?? string.Empty);
    }

    private static ToonEncodeOptions NormalizeEncodeOptions(ToonEncodeOptions? options)
    {
        var normalized = (options ?? new ToonEncodeOptions()).Clone();

        if (normalized.Indent <= 0)
        {
            throw new ToonizerException("Indent size must be a positive integer.");
        }

        if (normalized.FlattenDepth < 0)
        {
            normalized.FlattenDepth = 0;
        }

        return normalized;
    }

    private static ToonDecodeOptions NormalizeDecodeOptions(ToonDecodeOptions? options)
    {
        var normalized = (options ?? new ToonDecodeOptions()).Clone();

        if (normalized.Indent <= 0)
        {
            throw new ToonizerException("Indent size must be a positive integer.");
        }

        return normalized;
    }

    private static JsonNode? ConvertToNode(object? value, JsonSerializerOptions? serializerOptions)
    {
        if (value is JsonNode node)
        {
            return node;
        }

        if (value is null)
        {
            return null;
        }

        if (value is JsonDocument doc)
        {
            return JsonNode.Parse(doc.RootElement.GetRawText());
        }

        if (value is JsonElement element)
        {
            return JsonNode.Parse(element.GetRawText());
        }

        if (value is string str)
        {
            return JsonValue.Create(str);
        }

        if (value is bool boolean)
        {
            return JsonValue.Create(boolean);
        }

        return value switch
        {
            byte b => JsonValue.Create(b),
            sbyte sb => JsonValue.Create(sb),
            short s => JsonValue.Create(s),
            ushort us => JsonValue.Create(us),
            int i => JsonValue.Create(i),
            uint ui => JsonValue.Create(ui),
            long l => JsonValue.Create(l),
            ulong ul => JsonValue.Create(ul),
            float f => JsonValue.Create(f),
            double d => JsonValue.Create(d),
            decimal m => JsonValue.Create(m),
            _ => JsonSerializer.SerializeToNode(value, serializerOptions ?? new JsonSerializerOptions(JsonSerializerDefaults.General)),
        };
    }
}
