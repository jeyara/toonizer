using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;

namespace Toonizer;

internal sealed class ToonEncoder
{
    private readonly ToonEncodeOptions _options;
    private readonly HashSet<string> _literalPaths = new(StringComparer.Ordinal);
    public ToonEncoder(ToonEncodeOptions options)
    {
        _options = options;
    }

    public string Encode(JsonNode? node)
    {
        var prepared = PrepareNode(node);
        if (prepared is null)
        {
            return "null";
        }

        var lines = new List<string>();

        switch (prepared)
        {
            case JsonObject obj:
                WriteObject(obj, 0, lines);
                break;
            case JsonArray array:
                WriteArray(array, null, 0, lines);
                break;
            case JsonValue primitive:
                lines.Add(EncodePrimitive(primitive, _options.Delimiter, false));
                break;
        }

        return string.Join('\n', lines);
    }

    private JsonNode? PrepareNode(JsonNode? node)
    {
        var normalized = NormalizeNode(node);
        _literalPaths.Clear();
        if (normalized is JsonObject obj)
        {
            CollectLiteralPaths(obj);
        }
        else if (normalized is JsonArray array)
        {
            CollectLiteralPaths(array);
        }

        if (_options.KeyFolding == KeyFoldingMode.Safe)
        {
            return FoldNode(normalized, null);
        }

        return normalized;
    }

    private JsonNode? NormalizeNode(JsonNode? node)
    {
        switch (node)
        {
            case null:
                return null;
            case JsonObject obj:
            {
                var clone = new JsonObject();
                foreach (var property in obj)
                {
                    clone[property.Key] = NormalizeNode(property.Value);
                }
                return clone;
            }
            case JsonArray array:
            {
                var clone = new JsonArray();
                foreach (var item in array)
                {
                    clone.Add(NormalizeNode(item));
                }
                return clone;
            }
            case JsonValue value:
            {
                if (value.TryGetValue<double>(out var dbl) && (double.IsNaN(dbl) || double.IsInfinity(dbl)))
                {
                    return null;
                }

                return value.DeepClone();
            }
            default:
                return node?.DeepClone();
        }
    }

    private JsonNode? FoldNode(JsonNode? node, string? currentPath)
    {
        switch (node)
        {
            case null:
                return null;
            case JsonArray array:
            {
                var clone = new JsonArray();
                foreach (var item in array)
                {
                    clone.Add(FoldNode(item, currentPath));
                }
                return clone;
            }
            case JsonObject obj:
                return FoldObject(obj, currentPath);
            default:
                return node?.DeepClone();
        }
    }

    private JsonObject FoldObject(JsonObject obj, string? currentPath)
    {
        var literalKeys = new HashSet<string>(obj.Select(p => p.Key), StringComparer.Ordinal);
        var folded = new JsonObject();

        foreach (var property in obj)
        {
            var clonedValue = property.Value?.DeepClone();
            var (key, value, suppressChildFolding) = FoldChain(property.Key, clonedValue, literalKeys, currentPath);
            var nextPath = CombinePath(currentPath, key);
            folded[key] = suppressChildFolding ? value : FoldNode(value, nextPath);
        }

        return folded;
    }

    private (string Key, JsonNode? Value, bool SuppressChildFolding) FoldChain(string key, JsonNode? value, HashSet<string> literalKeys, string? currentPath)
    {
        if (!IsFoldableSegment(key))
        {
            return (key, value, false);
        }

        var maxSegments = _options.FlattenDepth <= 0 ? 1 : _options.FlattenDepth;
        if (maxSegments < 2)
        {
            return (key, value, false);
        }

        var segments = new List<string> { key };
        var currentValue = value;

        while (segments.Count < maxSegments)
        {
            if (currentValue is not JsonObject child || child.Count != 1)
            {
                break;
            }

            var next = child.First();
            if (!IsFoldableSegment(next.Key))
            {
                break;
            }

            segments.Add(next.Key);
            currentValue = next.Value;
        }

        if (segments.Count == 1)
        {
            return (key, value, false);
        }

        var foldedKey = string.Join('.', segments);
        var fullPath = CombinePath(currentPath, foldedKey);
        if (_literalPaths.Contains(fullPath))
        {
            return (key, value, false);
        }

        if (literalKeys.Contains(foldedKey) && foldedKey != key)
        {
            return (key, value, false);
        }

        var suppress = segments.Count == maxSegments
                       && currentValue is JsonObject continuation
                       && continuation.Count == 1
                       && IsFoldableSegment(continuation.First().Key);
        return (foldedKey, currentValue?.DeepClone(), suppress);
    }

    private static bool IsFoldableSegment(string segment)
    {
        if (segment.Length == 0)
        {
            return false;
        }

        if (!char.IsLetter(segment[0]) && segment[0] != '_')
        {
            return false;
        }

        if (segment.Contains('.', StringComparison.Ordinal))
        {
            return false;
        }

        for (var i = 1; i < segment.Length; i++)
        {
            var c = segment[i];
            if (!char.IsLetterOrDigit(c) && c != '_')
            {
                return false;
            }
        }

        return true;
    }

    private void CollectLiteralPaths(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var property in obj)
                {
                    _literalPaths.Add(property.Key);
                    CollectLiteralPaths(property.Value);
                }
                break;
            case JsonArray array:
                foreach (var item in array)
                {
                    CollectLiteralPaths(item);
                }
                break;
        }
    }

    private static string CombinePath(string? prefix, string key) =>
        string.IsNullOrEmpty(prefix) ? key : $"{prefix}.{key}";

    private void WriteObject(JsonObject obj, int depth, List<string> lines)
    {
        if (depth == 0 && obj.Count == 0)
        {
            return;
        }

        foreach (var property in obj)
        {
            WriteField(property.Key, property.Value, depth, lines);
        }
    }

    private void WriteField(string key, JsonNode? value, int depth, List<string> lines)
    {
        var indent = Indent(depth);
        var keyLiteral = EncodeKeyLiteral(key);

        switch (value)
        {
            case null:
                lines.Add($"{indent}{keyLiteral}: null");
                break;
            case JsonValue primitive:
            {
                var encoded = EncodePrimitive(primitive, _options.Delimiter, false);
                lines.Add($"{indent}{keyLiteral}: {encoded}");
                break;
            }
            case JsonObject obj:
            {
                lines.Add($"{indent}{keyLiteral}:");
                WriteObject(obj, depth + 1, lines);
                break;
            }
            case JsonArray array:
                WriteArray(array, key, depth, lines);
                break;
        }
    }

    private void WriteArray(JsonArray array, string? key, int depth, List<string> lines, string? listPrefix = null)
    {
        var format = DetermineArrayFormat(array, out var fields);
        var indent = Indent(depth);
        var prefix = listPrefix ?? string.Empty;
        var keyLiteral = key is null ? string.Empty : EncodeKeyLiteral(key);

        var header = new StringBuilder();
        header.Append(indent);
        header.Append(prefix);
        header.Append(keyLiteral);
        header.Append('[');
        header.Append(array.Count);
        header.Append(_options.Delimiter.ToBracketSuffix());
        header.Append(']');

        if (format == ArrayFormat.Tabular && fields is not null && fields.Count > 0)
        {
            header.Append('{');
            header.Append(string.Join(_options.Delimiter.ToSymbol(), fields.Select(EncodeKeyLiteral)));
            header.Append('}');
        }

        var headerLine = header.ToString();

        switch (format)
        {
            case ArrayFormat.InlinePrimitive:
            {
                if (array.Count == 0)
                {
                    lines.Add($"{headerLine}:");
                    return;
                }

                var values = array.Select(item => EncodePrimitive(item as JsonValue, _options.Delimiter, true));
                lines.Add($"{headerLine}: {string.Join(_options.Delimiter.ToSymbol(), values)}");
                return;
            }
            case ArrayFormat.Tabular:
                lines.Add($"{headerLine}:");
                WriteTabularRows(array, fields!, depth + 1, lines);
                return;
            case ArrayFormat.List:
                lines.Add($"{headerLine}:");
                WriteListItems(array, depth + 1, lines);
                return;
        }
    }

    private void WriteTabularRows(JsonArray array, List<string> fields, int depth, List<string> lines)
    {
        var indent = Indent(depth);
        var delimiter = _options.Delimiter.ToSymbol();

        foreach (var item in array)
        {
            if (item is not JsonObject obj)
            {
                continue;
            }

            var rowValues = new List<string>(fields.Count);
            foreach (var field in fields)
            {
                obj.TryGetPropertyValue(field, out var cell);
                rowValues.Add(EncodePrimitive(cell as JsonValue, _options.Delimiter, true));
            }

            lines.Add($"{indent}{string.Join(delimiter, rowValues)}");
        }
    }

    private void WriteListItems(JsonArray array, int depth, List<string> lines)
    {
        var indent = Indent(depth);

        foreach (var item in array)
        {
            switch (item)
            {
                case null:
                    lines.Add($"{indent}- null");
                    break;
                case JsonValue primitive:
                    lines.Add($"{indent}- {EncodePrimitive(primitive, _options.Delimiter, false)}");
                    break;
                case JsonObject obj:
                    WriteListObjectItem(obj, depth, lines);
                    break;
                case JsonArray nested:
                    WriteArray(nested, null, depth, lines, "- ");
                    break;
            }
        }
    }

    private void WriteListObjectItem(JsonObject obj, int depth, List<string> lines)
    {
        var indent = Indent(depth);
        if (obj.Count == 0)
        {
            lines.Add($"{indent}-");
            return;
        }

        var index = 0;
        foreach (var property in obj)
        {
            if (index == 0)
            {
                WriteFirstListField(property.Key, property.Value, depth, lines);
            }
            else
            {
                WriteField(property.Key, property.Value, depth + 1, lines);
            }

            index++;
        }
    }

    private void WriteFirstListField(string key, JsonNode? value, int depth, List<string> lines)
    {
        var indent = Indent(depth);
        var keyLiteral = EncodeKeyLiteral(key);

        switch (value)
        {
            case null:
                lines.Add($"{indent}- {keyLiteral}: null");
                break;
            case JsonValue primitive:
                lines.Add($"{indent}- {keyLiteral}: {EncodePrimitive(primitive, _options.Delimiter, false)}");
                break;
            case JsonObject obj:
                lines.Add($"{indent}- {keyLiteral}:");
                WriteObject(obj, depth + 1, lines);
                break;
            case JsonArray array:
                WriteArray(array, key, depth, lines, "- ");
                break;
        }
    }

    private ArrayFormat DetermineArrayFormat(JsonArray array, out List<string> fields)
    {
        fields = new List<string>();
        if (array.Count == 0 || array.All(IsPrimitive))
        {
            return ArrayFormat.InlinePrimitive;
        }

        if (TryGetTabularFields(array, out fields))
        {
            return ArrayFormat.Tabular;
        }

        fields = new List<string>();
        return ArrayFormat.List;
    }

    private bool TryGetTabularFields(JsonArray array, out List<string> fields)
    {
        fields = new List<string>();
        if (array.Count == 0)
        {
            return false;
        }

        if (!array.All(item => item is JsonObject obj && IsPrimitiveObject(obj)))
        {
            return false;
        }

        var first = (JsonObject)array[0]!;
        fields = first.Select(p => p.Key).ToList();

        foreach (var node in array)
        {
            if (node is not JsonObject entry)
            {
                continue;
            }

            if (!HasSameKeys(entry, fields))
            {
                fields = new List<string>();
                return false;
            }
        }

        return true;
    }

    private static bool HasSameKeys(JsonObject obj, List<string> referenceKeys)
    {
        if (obj.Count != referenceKeys.Count)
        {
            return false;
        }

        foreach (var key in referenceKeys)
        {
            if (!obj.ContainsKey(key))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsPrimitiveObject(JsonObject obj) =>
        obj.All(property => IsPrimitive(property.Value));

    private static bool IsPrimitive(JsonNode? node) =>
        node is null or JsonValue;

    private string EncodePrimitive(JsonValue? primitive, ToonDelimiter delimiter, bool arrayScope)
    {
        if (primitive is null)
        {
            return "null";
        }

        if (primitive.TryGetValue<int>(out var intValue))
        {
            return intValue.ToString(CultureInfo.InvariantCulture);
        }

        if (primitive.TryGetValue<bool>(out var boolean))
        {
            return boolean ? "true" : "false";
        }

        if (primitive.TryGetValue<long>(out var longValue))
        {
            return longValue.ToString(CultureInfo.InvariantCulture);
        }

        if (primitive.TryGetValue<ulong>(out var ulongValue))
        {
            return ulongValue.ToString(CultureInfo.InvariantCulture);
        }

        if (primitive.TryGetValue<decimal>(out var decimalValue))
        {
            return FormatDecimal(decimalValue);
        }

        if (primitive.TryGetValue<double>(out var doubleValue))
        {
            return FormatDouble(doubleValue);
        }

        if (primitive.TryGetValue<string>(out var text))
        {
            return EncodeString(text, arrayScope ? delimiter : _options.Delimiter);
        }

        return primitive.ToJsonString();
    }

    private string EncodeString(string value, ToonDelimiter delimiter)
    {
        var delimiterChar = delimiter.ToSymbol();
        if (!NeedsQuoting(value, delimiterChar))
        {
            return value;
        }

        return $"\"{Escape(value)}\"";
    }

    private static string Escape(string value)
    {
        var builder = new StringBuilder();
        foreach (var c in value)
        {
            switch (c)
            {
                case '\\':
                    builder.Append(@"\\");
                    break;
                case '"':
                    builder.Append("\\\"");
                    break;
                case '\n':
                    builder.Append("\\n");
                    break;
                case '\r':
                    builder.Append("\\r");
                    break;
                case '\t':
                    builder.Append("\\t");
                    break;
                default:
                    builder.Append(c);
                    break;
            }
        }

        return builder.ToString();
    }

    private bool NeedsQuoting(string value, char delimiter)
    {
        if (value.Length == 0)
        {
            return true;
        }

        if (char.IsWhiteSpace(value[0]) || char.IsWhiteSpace(value[^1]))
        {
            return true;
        }

        if (value == "true" || value == "false" || value == "null")
        {
            return true;
        }

        if (LooksNumeric(value))
        {
            return true;
        }

        if (value.Length > 1 && value[0] == '0' && char.IsDigit(value[1]))
        {
            return true;
        }

        if (value.StartsWith("-", StringComparison.Ordinal))
        {
            return true;
        }

        if (value.IndexOfAny(new[] { ':', '"', '\\', '[', ']', '{', '}' }) >= 0)
        {
            return true;
        }

        if (value.IndexOfAny(new[] { '\n', '\r', '\t' }) >= 0)
        {
            return true;
        }

        if (value.Contains(delimiter, StringComparison.Ordinal))
        {
            return true;
        }

        if (value.StartsWith("-", StringComparison.Ordinal))
        {
            return true;
        }

        return false;
    }

    private static bool LooksNumeric(string token)
    {
        if (token.Length == 0)
        {
            return false;
        }

        var i = 0;
        if (token[0] is '+' or '-')
        {
            i++;
            if (i >= token.Length)
            {
                return false;
            }
        }

        var hasDigits = false;
        var hasDecimal = false;

        for (; i < token.Length; i++)
        {
            var c = token[i];
            if (char.IsDigit(c))
            {
                hasDigits = true;
                continue;
            }

            if (c == '.' && !hasDecimal)
            {
                hasDecimal = true;
                continue;
            }

            if ((c == 'e' || c == 'E') && hasDigits)
            {
                i++;
                if (i < token.Length && (token[i] == '+' || token[i] == '-'))
                {
                    i++;
                }

                if (i >= token.Length)
                {
                    return false;
                }

                for (; i < token.Length; i++)
                {
                    if (!char.IsDigit(token[i]))
                    {
                        return false;
                    }
                }

                return true;
            }

            return false;
        }

        return hasDigits;
    }

    private static string FormatDecimal(decimal value)
    {
        if (value == 0)
        {
            return "0";
        }

        var text = value.ToString("0.###############################", CultureInfo.InvariantCulture);
        return TrimFraction(text);
    }

    private static string FormatDouble(double value)
    {
        if (Math.Abs(value) < double.Epsilon)
        {
            return "0";
        }

        var text = value.ToString("0.###############################", CultureInfo.InvariantCulture);
        return TrimFraction(text);
    }

    private static string TrimFraction(string text)
    {
        if (!text.Contains('.', StringComparison.Ordinal))
        {
            return text;
        }

        text = text.TrimEnd('0');
        if (text.EndsWith(".", StringComparison.Ordinal))
        {
            text = text[..^1];
        }

        return text.Length == 0 ? "0" : text;
    }

    private string EncodeKeyLiteral(string key) =>
        IsSafeKey(key) ? key : $"\"{Escape(key)}\"";

    private static bool IsSafeKey(string key)
    {
        if (key.Length == 0)
        {
            return false;
        }

        if (!char.IsLetter(key[0]) && key[0] != '_')
        {
            return false;
        }

        for (var i = 1; i < key.Length; i++)
        {
            var c = key[i];
            if (!char.IsLetterOrDigit(c) && c != '_' && c != '.')
            {
                return false;
            }
        }

        return true;
    }

    private string Indent(int depth) => depth == 0 ? string.Empty : new string(' ', depth * _options.Indent);

    private enum ArrayFormat
    {
        InlinePrimitive,
        Tabular,
        List,
    }
}
