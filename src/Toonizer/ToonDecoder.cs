using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

namespace Toonizer;

internal sealed class ToonDecoder
{
    private readonly ToonDecodeOptions _options;
    private List<LineInfo> _lines = [];
    private int _index;
    private readonly Dictionary<JsonObject, HashSet<string>> _quotedKeys = new(ReferenceEqualityComparer.Instance);

    public ToonDecoder(ToonDecodeOptions options)
    {
        _options = options;
    }

    public JsonNode? Decode(string text)
    {
        _lines = Tokenize(text);
        _index = 0;
        _quotedKeys.Clear();

        var firstNonBlank = FindNextNonBlankIndex(0);
        if (firstNonBlank == -1)
        {
            return ApplyPathExpansion(new JsonObject());
        }

        var nonBlankIndices = GetNonBlankIndices();

        var firstLine = _lines[firstNonBlank];

        if (TryParseArrayHeader(firstLine, out var header))
        {
            _index = firstNonBlank;
            var array = ParseArray(header);
            EnsureNoTrailingContent();
            return ApplyPathExpansion(array);
        }

        if (IsSinglePrimitiveDocument(nonBlankIndices, firstLine))
        {
            _index = firstNonBlank + 1;
            var node = ParseStandalonePrimitive(firstLine);
            EnsureNoTrailingContent();
            return node;
        }

        _index = 0;
        var rootObject = ParseObject(0);
        EnsureNoTrailingContent();
        return ApplyPathExpansion(rootObject);
    }

    private void EnsureNoTrailingContent()
    {
        for (var i = _index; i < _lines.Count; i++)
        {
            if (!_lines[i].IsBlank)
            {
                throw new ToonizerException($"Unexpected content after document end on line {_lines[i].Number}.");
            }
        }
    }

    private bool IsSinglePrimitiveDocument(List<int> nonBlankIndices, LineInfo candidate)
    {
        if (nonBlankIndices.Count != 1 || candidate.Depth != 0)
        {
            return false;
        }

        var trimmed = candidate.Content.AsSpan().Trim();
        if (trimmed.Length == 0)
        {
            return true;
        }

        if (StartsWithBracket(trimmed))
        {
            return false;
        }

        return !ContainsTopLevelColon(trimmed);
    }

    private static bool StartsWithBracket(ReadOnlySpan<char> span)
    {
        var trimmed = span.TrimStart();
        return trimmed.StartsWith("[");
    }

    private static bool ContainsTopLevelColon(ReadOnlySpan<char> span)
    {
        var inQuotes = false;
        var escape = false;

        for (var i = 0; i < span.Length; i++)
        {
            var c = span[i];
            if (inQuotes)
            {
                if (escape)
                {
                    escape = false;
                    continue;
                }

                if (c == '\\')
                {
                    escape = true;
                    continue;
                }

                if (c == '"')
                {
                    inQuotes = false;
                }

                continue;
            }

            if (c == '"')
            {
                inQuotes = true;
                continue;
            }

            if (c == ':')
            {
                return true;
            }
        }

        return false;
    }

    private JsonNode? ParseStandalonePrimitive(LineInfo line)
    {
        var content = line.Content.Trim();
        if (content.Length == 0)
        {
            return JsonValue.Create(string.Empty);
        }

        if (content[0] == '"')
        {
            var (value, consumed) = ParseQuotedString(content.AsSpan(), line.Number);
            if (consumed != content.Length)
            {
                throw new ToonizerException($"Unexpected trailing characters after primitive on line {line.Number}.");
            }

            return JsonValue.Create(value);
        }

        return ParseUnquotedValue(content, line.Number);
    }

    private JsonObject ParseObject(int depth)
    {
        var obj = new JsonObject();

        while (_index < _lines.Count)
        {
            var line = _lines[_index];
            if (line.IsBlank)
            {
                _index++;
                continue;
            }

            if (line.Depth < depth)
            {
                break;
            }

            if (line.Depth > depth)
            {
                throw new ToonizerException($"Unexpected indentation on line {line.Number}.");
            }

            ParseObjectLine(line, obj, depth);
        }

        return obj;
    }

    private void ParseObjectLine(LineInfo line, JsonObject target, int depth)
    {
        var span = line.Content.AsSpan();
        var reader = new SpanReader(span);
        var key = ParseKey(ref reader, line.Number, out var wasQuoted);

        if (reader.End)
        {
            throw new ToonizerException($"Expected ':' or '[' after key on line {line.Number}.");
        }

        if (reader.Current == '[')
        {
            var header = ParseArrayHeader(ref reader, key, line);
            var array = ParseArray(header);
            target[key] = array;
            MarkQuotedKey(target, key, wasQuoted);
            return;
        }

        if (reader.Current != ':')
        {
            throw new ToonizerException($"Expected ':' after key on line {line.Number}.");
        }

        reader.Advance();
        if (reader.End)
        {
            _index++;
            var child = ParseObject(depth + 1);
            target[key] = child;
            MarkQuotedKey(target, key, wasQuoted);
            return;
        }

        if (reader.Current != ' ')
        {
            throw new ToonizerException($"Missing space after ':' on line {line.Number}.");
        }

        reader.Advance();
        var valueText = reader.ReadToEnd();
        var value = ParseInlineValue(valueText, line.Number);
        target[key] = value;
        MarkQuotedKey(target, key, wasQuoted);
        _index++;
    }

    private JsonNode? ParseInlineValue(ReadOnlySpan<char> span, int lineNumber)
    {
        var trimmed = span.TrimEnd();
        if (trimmed.Length == 0)
        {
            throw new ToonizerException($"Missing value after ':' on line {lineNumber}.");
        }

        if (trimmed[0] == '"')
        {
            var (value, consumed) = ParseQuotedString(trimmed, lineNumber);
            if (consumed != trimmed.Length)
            {
                throw new ToonizerException($"Unexpected characters after quoted value on line {lineNumber}.");
            }

            return JsonValue.Create(value);
        }

        return ParseUnquotedValue(trimmed.Trim().ToString(), lineNumber);
    }

    private JsonArray ParseArray(ArrayHeader header)
    {
        _index = header.SourceIndex;

        // Advance past the header line to begin reading body rows/items.
        _index++;

        if (header.Fields.Count > 0)
        {
            return ParseTabularArray(header);
        }

        if (!string.IsNullOrEmpty(header.InlineValues))
        {
            return ParseInlineArray(header);
    }

        return ParseListArray(header);
    }

    private JsonArray ParseInlineArray(ArrayHeader header)
    {
        var tokens = SplitValues(header.InlineValues, header.Delimiter, header.LineNumber);
        if (tokens.Count != header.Length)
        {
            throw new ToonizerException($"Array length mismatch on line {header.LineNumber}: expected {header.Length} values but found {tokens.Count}.");
        }

        var array = new JsonArray();
        foreach (var token in tokens)
        {
            array.Add(CreateValueFromToken(token, header.LineNumber));
        }

        return array;
    }

    private JsonArray ParseTabularArray(ArrayHeader header)
    {
        var array = new JsonArray();
        var expectedDepth = header.Depth + 1;

        while (_index < _lines.Count)
        {
            var line = _lines[_index];
            if (line.IsBlank)
            {
                if (_options.Strict && array.Count < header.Length)
                {
                    throw new ToonizerException($"Blank line inside array on line {line.Number}.");
                }

                _index++;
                continue;
            }

            if (line.Depth < expectedDepth)
            {
                break;
            }

            if (line.Depth > expectedDepth)
            {
                throw new ToonizerException($"Unexpected indentation inside array on line {line.Number}.");
            }

            if (!LooksLikeTabularRow(line.Content.AsSpan(), header.DelimiterSymbol))
            {
                break;
            }

            var tokens = SplitValues(line.Content, header.Delimiter, line.Number);
            if (tokens.Count != header.Fields.Count)
            {
                throw new ToonizerException($"Row on line {line.Number} does not match header field count ({header.Fields.Count}).");
            }

            var row = new JsonObject();
            for (var i = 0; i < header.Fields.Count; i++)
            {
                var field = header.Fields[i];
                row[field.Name] = CreateValueFromToken(tokens[i], line.Number);
                MarkQuotedKey(row, field.Name, field.WasQuoted);
            }

            array.Add(row);
            _index++;
        }

        if (array.Count != header.Length)
        {
            throw new ToonizerException($"Array length mismatch on line {header.LineNumber}: expected {header.Length} rows but found {array.Count}.");
        }

        return array;
    }

    private JsonArray ParseListArray(ArrayHeader header)
    {
        var array = new JsonArray();
        var expectedDepth = header.Depth + 1;

        while (_index < _lines.Count)
        {
            var line = _lines[_index];

            if (line.IsBlank)
            {
                if (_options.Strict && array.Count < header.Length)
                {
                    throw new ToonizerException($"Blank line inside array on line {line.Number}.");
                }

                _index++;
                continue;
            }

            if (line.Depth < expectedDepth)
            {
                break;
            }

            if (line.Depth > expectedDepth)
            {
                throw new ToonizerException($"Unexpected indentation inside array on line {line.Number}.");
            }

            if (!line.Content.StartsWith("-"))
            {
                break;
            }

            var item = ParseListItem(line, header);
            array.Add(item);
        }

        if (array.Count != header.Length)
        {
            throw new ToonizerException($"Array length mismatch on line {header.LineNumber}: expected {header.Length} items but found {array.Count}.");
        }

        return array;
    }

    private JsonNode? ParseListItem(LineInfo line, ArrayHeader header)
    {
        var content = line.Content;
        var remainder = content.Length == 1 ? string.Empty : content[1..];
        if (remainder.Length > 0)
        {
            if (remainder[0] != ' ')
            {
                throw new ToonizerException($"List items must use '- ' prefix (line {line.Number}).");
            }

            remainder = remainder[1..];
        }

        var lineNumber = line.Number;
        var hyphenDepth = line.Depth;

        _index++;

        if (string.IsNullOrWhiteSpace(remainder))
        {
            return new JsonObject();
        }

        if (remainder.StartsWith("["))
        {
            var headerFromList = ParseArrayHeaderFromContent(remainder.AsSpan(), null, hyphenDepth, lineNumber);
            headerFromList.SourceIndex = _index - 1;
            return ParseArray(headerFromList);
        }

        if (LooksLikeObjectField(remainder.AsSpan()))
        {
            var obj = new JsonObject();
            ParseObjectFieldContent(remainder.AsSpan(), obj, hyphenDepth, lineNumber, fromListItem: true);
            ParseAdditionalListFields(obj, hyphenDepth + 1);
            return obj;
        }

        var token = TokenSlice.Unquoted(remainder.Trim());
        return CreateValueFromToken(token, lineNumber);
    }

    private void ParseObjectFieldContent(ReadOnlySpan<char> span, JsonObject target, int depth, int lineNumber, bool fromListItem = false)
    {
        var reader = new SpanReader(span);
        var key = ParseKey(ref reader, lineNumber, out var wasQuoted);

        if (reader.End)
        {
            throw new ToonizerException($"Expected ':' or '[' after key on line {lineNumber}. Content: '{span.ToString()}'");
        }

        if (reader.Current == '[')
        {
            var virtualLine = new LineInfo(lineNumber, span.ToString(), depth, false)
            {
                SourceIndex = _index - 1,
            };
            var header = ParseArrayHeader(ref reader, key, virtualLine);
            var array = ParseArray(header);
            target[key] = array;
            MarkQuotedKey(target, key, wasQuoted);
            return;
        }

        if (reader.Current != ':')
        {
            throw new ToonizerException($"Expected ':' after key on line {lineNumber}.");
        }

        reader.Advance();
        if (reader.End)
        {
            var childDepth = depth + (fromListItem ? 2 : 1);
            var child = ParseObject(childDepth);
            target[key] = child;
            MarkQuotedKey(target, key, wasQuoted);
            return;
        }

        if (reader.Current != ' ')
        {
            throw new ToonizerException($"Missing space after ':' on line {lineNumber}.");
        }

        reader.Advance();
        var valueText = reader.ReadToEnd();
        var value = ParseInlineValue(valueText, lineNumber);
        target[key] = value;
        MarkQuotedKey(target, key, wasQuoted);
    }

    private void ParseAdditionalListFields(JsonObject target, int depth)
    {
        while (_index < _lines.Count)
        {
            var line = _lines[_index];
            if (line.IsBlank)
            {
                _index++;
                continue;
            }

            if (line.Depth < depth)
            {
                break;
            }

            if (line.Depth > depth)
            {
                throw new ToonizerException($"Unexpected indentation on line {line.Number}.");
            }

            ParseObjectLine(line, target, depth);
        }
    }

    private static bool LooksLikeObjectField(ReadOnlySpan<char> span)
    {
        if (span.Length == 0)
        {
            return false;
        }

        var reader = new SpanReader(span);
        if (!TryParseKey(ref reader, 0, out _, out var consumed, out _))
        {
            return false;
        }

        if (consumed >= span.Length)
        {
            return false;
        }

        var next = span[consumed];
        return next is ':' or '[';
    }

    private JsonNode? CreateValueFromToken(TokenSlice slice, int lineNumber)
    {
        if (slice.WasQuoted)
        {
            return JsonValue.Create(slice.Value);
        }

        return ParseUnquotedValue(slice.Value, lineNumber);
    }

    private JsonNode? ParseUnquotedValue(string token, int lineNumber)
    {
        if (token.Length == 0)
        {
            return JsonValue.Create(string.Empty);
        }

        if (token == "true")
        {
            return JsonValue.Create(true);
        }

        if (token == "false")
        {
            return JsonValue.Create(false);
        }

        if (token == "null")
        {
            return null;
        }

        if (TryParseNumber(token, out var numerical))
        {
            return numerical;
        }

        return JsonValue.Create(token);
    }

    private bool TryParseNumber(string token, out JsonNode? result)
    {
        result = null;

        if (!IsNumberLike(token) || HasForbiddenLeadingZero(token))
        {
            return false;
        }

        if (decimal.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out var decimalValue))
        {
            if (decimalValue == 0)
            {
                result = JsonValue.Create(0);
                return true;
            }

            if (decimalValue == Math.Truncate(decimalValue) &&
                decimalValue >= long.MinValue &&
                decimalValue <= long.MaxValue)
            {
                result = JsonValue.Create((long)decimalValue);
                return true;
            }

            var normalized = NormalizeDecimal(decimalValue);
            result = JsonValue.Create(normalized);
            return true;
        }

        if (double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out var doubleValue))
        {
            if (double.IsNaN(doubleValue) || double.IsInfinity(doubleValue))
            {
                return false;
            }

            if (doubleValue == 0)
            {
                result = JsonValue.Create(0);
                return true;
            }

            result = JsonValue.Create(doubleValue);
            return true;
        }

        return false;
    }

    private static decimal NormalizeDecimal(decimal value)
    {
        if (value == 0)
        {
            return 0;
        }

        var text = value.ToString("0.###############################", CultureInfo.InvariantCulture);
        if (decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var normalized))
        {
            return normalized;
        }

        return value;
    }

    private static bool HasForbiddenLeadingZero(string token)
    {
        if (token.Length > 1 && token[0] == '0' && char.IsDigit(token[1]))
        {
            return true;
        }

        if (token.Length > 2 && token[0] == '-' && token[1] == '0')
        {
            var next = token[2];
            if (char.IsDigit(next) && next != '.' && next != 'e' && next != 'E')
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsNumberLike(string token)
    {
        var seenDecimal = false;
        var seenExponent = false;

        for (var i = 0; i < token.Length; i++)
        {
            var c = token[i];

            if (i == 0 && (c == '-' || c == '+'))
            {
                continue;
            }

            if (char.IsDigit(c))
            {
                continue;
            }

            if (c == '.')
            {
                if (seenDecimal || seenExponent)
                {
                    return false;
                }

                seenDecimal = true;
                continue;
            }

            if (c is 'e' or 'E')
            {
                if (seenExponent || i == token.Length - 1)
                {
                    return false;
                }

                seenExponent = true;
                if (token[i + 1] is '+' or '-')
                {
                    i++;
                }
                continue;
            }

            return false;
        }

        return true;
    }

    private ArrayHeader ParseArrayHeader(ref SpanReader reader, string? key, LineInfo lineInfo)
    {
        var span = reader.Remaining;
        if (span.Length == 0 || span[0] != '[')
        {
            throw new ToonizerException($"Invalid array header on line {lineInfo.Number}.");
        }

        var header = ParseArrayHeaderFromContent(span, key, lineInfo.Depth, lineInfo.Number);
        header.SourceIndex = lineInfo.SourceIndex;
        return header;
    }

    private ArrayHeader ParseArrayHeaderFromContent(ReadOnlySpan<char> span, string? key, int depth, int lineNumber)
    {
        var reader = new SpanReader(span);
        if (reader.Current != '[')
        {
            throw new ToonizerException($"Invalid array header on line {lineNumber}.");
        }

        reader.Advance();
        if (!reader.TryReadDigits(out var lengthText) || lengthText.Length == 0)
        {
            throw new ToonizerException($"Missing array length in header on line {lineNumber}.");
        }

        if (!int.TryParse(lengthText.ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out var length))
        {
            throw new ToonizerException($"Invalid array length on line {lineNumber}.");
        }

        var delimiter = ToonDelimiter.Comma;
        if (!reader.End && reader.Current is '\t' or '|')
        {
            delimiter = reader.Current == '\t' ? ToonDelimiter.Tab : ToonDelimiter.Pipe;
            reader.Advance();
        }

        if (reader.End || reader.Current != ']')
        {
            throw new ToonizerException($"Unterminated array header on line {lineNumber}.");
        }

        reader.Advance();

        var fields = new List<FieldSpec>();
        if (!reader.End && reader.Current == '{')
        {
            reader.Advance();
            fields = ParseFieldList(ref reader, delimiter, lineNumber);
            if (reader.End || reader.Current != '}')
            {
                throw new ToonizerException($"Unterminated field list on line {lineNumber}.");
            }

            reader.Advance();
        }

        if (reader.End || reader.Current != ':')
        {
            throw new ToonizerException($"Missing ':' after array header on line {lineNumber}.");
        }

        reader.Advance();
        var inlineValues = reader.End ? string.Empty : reader.ReadToEnd().ToString();
        if (inlineValues.Length > 0)
        {
            if (inlineValues[0] != ' ')
            {
                throw new ToonizerException($"Inline arrays must include a space after ':' (line {lineNumber}).");
            }

            inlineValues = inlineValues[1..];
        }

        return new ArrayHeader(key, length, delimiter, fields, inlineValues, depth, lineNumber);
    }

    private static List<FieldSpec> ParseFieldList(ref SpanReader reader, ToonDelimiter delimiter, int lineNumber)
    {
        var fields = new List<FieldSpec>();
        var delimChar = delimiter.ToSymbol();

        while (true)
        {
            if (reader.End)
            {
                throw new ToonizerException($"Unterminated field list on line {lineNumber}.");
            }

            var key = ParseKey(ref reader, lineNumber, out var wasQuoted);
            fields.Add(new FieldSpec(key, wasQuoted));

            if (reader.End)
            {
                break;
            }

            if (reader.Current == delimChar)
            {
                reader.Advance();
                continue;
            }

            break;
        }

        return fields;
    }

    private List<TokenSlice> SplitValues(string text, ToonDelimiter delimiter, int lineNumber)
    {
        var tokens = new List<TokenSlice>();
        var current = new StringBuilder();
        var delimChar = delimiter.ToSymbol();
        var escape = false;
        var inQuotes = false;
        var tokenQuoted = false;

        void CommitToken()
        {
            var raw = current.ToString();
            var value = tokenQuoted ? raw : raw.Trim();
            tokens.Add(new TokenSlice(value, tokenQuoted));
            current.Clear();
            tokenQuoted = false;
        }

        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (inQuotes)
            {
                if (escape)
                {
                    current.Append(ParseEscape(c, lineNumber));
                    escape = false;
                    continue;
                }

                if (c == '\\')
                {
                    escape = true;
                    continue;
                }

                if (c == '"')
                {
                    inQuotes = false;
                    continue;
                }

                current.Append(c);
                continue;
            }

            if (c == '"')
            {
                inQuotes = true;
                tokenQuoted = true;
                continue;
            }

            if (c == delimChar)
            {
                CommitToken();
                continue;
            }

            if (char.IsWhiteSpace(c))
            {
                if (!tokenQuoted && current.Length > 0)
                {
                    current.Append(c);
                }

                continue;
            }

            current.Append(c);
        }

        if (escape || inQuotes)
        {
            throw new ToonizerException($"Unterminated quoted value on line {lineNumber}.");
        }

        CommitToken();
        return tokens;
    }

    private static bool LooksLikeTabularRow(ReadOnlySpan<char> span, char delimiter)
    {
        var inQuotes = false;
        var escape = false;
        var firstColon = -1;
        var firstDelimiter = -1;

        for (var i = 0; i < span.Length; i++)
        {
            var c = span[i];
            if (inQuotes)
            {
                if (escape)
                {
                    escape = false;
                    continue;
                }

                if (c == '\\')
                {
                    escape = true;
                    continue;
                }

                if (c == '"')
                {
                    inQuotes = false;
                }

                continue;
            }

            if (c == '"')
            {
                inQuotes = true;
                continue;
            }

            if (c == delimiter && firstDelimiter == -1)
            {
                firstDelimiter = i;
                continue;
            }

            if (c == ':' && firstColon == -1)
            {
                firstColon = i;
                continue;
            }
        }

        if (firstColon == -1)
        {
            return true;
        }

        if (firstDelimiter == -1)
        {
            return false;
        }

        return firstDelimiter < firstColon;
    }

    private List<LineInfo> Tokenize(string text)
    {
        var normalized = text.Replace("\r\n", "\n", StringComparison.Ordinal)
                             .Replace("\r", "\n", StringComparison.Ordinal);
        var parts = normalized.Split('\n');
        var result = new List<LineInfo>(parts.Length);

        for (var i = 0; i < parts.Length; i++)
        {
            var raw = parts[i];
            var lineNumber = i + 1;

            var indentSpaces = 0;
            var indentChars = 0;
            var hasTab = false;

            while (indentChars < raw.Length)
            {
                var c = raw[indentChars];
                if (c == ' ')
                {
                    indentSpaces++;
                }
                else if (c == '\t')
                {
                    hasTab = true;
                    indentSpaces += _options.Indent;
                }
                else
                {
                    break;
                }

                indentChars++;
            }

            var content = raw[indentChars..];
            var isBlank = string.IsNullOrWhiteSpace(content);
            var depth = indentSpaces / _options.Indent;

            if (_options.Strict && !isBlank)
            {
                if (hasTab)
                {
                    throw new ToonizerException($"Tabs are not allowed for indentation (line {lineNumber}).");
                }

                if (indentSpaces % _options.Indent != 0)
                {
                    throw new ToonizerException($"Indentation on line {lineNumber} must be a multiple of {_options.Indent}.");
                }
            }

            result.Add(new LineInfo(lineNumber, content, depth, isBlank)
            {
                SourceIndex = i,
            });
        }

        return result;
    }

    private int FindNextNonBlankIndex(int start)
    {
        for (var i = start; i < _lines.Count; i++)
        {
            if (!_lines[i].IsBlank)
            {
                return i;
            }
        }

        return -1;
    }

    private List<int> GetNonBlankIndices()
    {
        var indices = new List<int>();
        for (var i = 0; i < _lines.Count; i++)
        {
            if (!_lines[i].IsBlank)
            {
                indices.Add(i);
            }
        }

        return indices;
    }

    private bool TryParseArrayHeader(LineInfo line, out ArrayHeader header)
    {
        header = default!;

        var trimmed = line.Content.TrimStart();
        if (!trimmed.StartsWith("[", StringComparison.Ordinal))
        {
            return false;
        }

        header = ParseArrayHeaderFromContent(trimmed.AsSpan(), null, line.Depth, line.Number);
        header.SourceIndex = line.SourceIndex;
        return true;
    }

    private JsonNode? ApplyPathExpansion(JsonNode? node)
    {
        if (_options.ExpandPaths != PathExpansionMode.Safe)
        {
            return node;
        }

        return ExpandNode(node);
    }

    private void MarkQuotedKey(JsonObject target, string key, bool wasQuoted)
    {
        if (!wasQuoted)
        {
            return;
        }

        if (!_quotedKeys.TryGetValue(target, out var set))
        {
            set = new HashSet<string>();
            _quotedKeys[target] = set;
        }

        set.Add(key);
    }

    private bool WasQuotedKey(JsonObject target, string key) =>
        _quotedKeys.TryGetValue(target, out var set) && set.Contains(key);

    private JsonNode? ExpandNode(JsonNode? node)
    {
        if (node is JsonObject obj)
        {
            return ExpandObject(obj);
        }

        if (node is JsonArray array)
        {
            var expandedArray = new JsonArray();
            foreach (var item in array)
            {
                expandedArray.Add(ExpandNode(item));
            }

            return expandedArray;
        }

        return node?.DeepClone();
    }

    private JsonObject ExpandObject(JsonObject obj)
    {
        var expanded = new JsonObject();
        foreach (var property in obj)
        {
            var value = ExpandNode(property.Value);
            var quoted = WasQuotedKey(obj, property.Key);

            if (!quoted && ShouldExpandKey(property.Key))
            {
                InsertExpanded(expanded, property.Key, value);
            }
            else
            {
                if (_options.Strict && expanded.TryGetPropertyValue(property.Key, out var existing))
                {
                    throw new ToonizerException($"Expansion conflict at path '{property.Key}'.");
                }

                expanded[property.Key] = value;
            }
        }

        return expanded;
    }

    private void InsertExpanded(JsonObject target, string key, JsonNode? value)
    {
        var segments = key.Split('.', StringSplitOptions.RemoveEmptyEntries);
        var current = target;

        for (var i = 0; i < segments.Length; i++)
        {
            var segment = segments[i];
            var isLeaf = i == segments.Length - 1;

            if (isLeaf)
            {
                if (current.TryGetPropertyValue(segment, out var existing))
                {
                    if (_options.Strict)
                    {
                        throw new ToonizerException($"Expansion conflict at path '{key}'.");
                    }
                }

                current[segment] = value;
                return;
            }

            if (!current.TryGetPropertyValue(segment, out var next))
            {
                var created = new JsonObject();
                current[segment] = created;
                current = created;
                continue;
            }

            if (next is not JsonObject nextObject)
            {
                if (_options.Strict)
                {
                    throw new ToonizerException($"Expansion conflict at path '{segment}'.");
                }

                nextObject = new JsonObject();
                current[segment] = nextObject;
            }

            current = nextObject;
        }
    }

    private static bool ShouldExpandKey(string key)
    {
        if (!key.Contains('.'))
        {
            return false;
        }

        var segments = key.Split('.', StringSplitOptions.RemoveEmptyEntries);
        return segments.All(IsIdentifierSegment);
    }

    private static bool IsIdentifierSegment(string segment)
    {
        if (segment.Length == 0)
        {
            return false;
        }

        if (!IsKeyStart(segment[0]) || segment.Contains('.'))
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

    private static char ParseEscape(char c, int lineNumber) => c switch
    {
        '\\' => '\\',
        '"' => '"',
        'n' => '\n',
        'r' => '\r',
        't' => '\t',
        _ => throw new ToonizerException($"Invalid escape sequence on line {lineNumber}."),
    };

    private static (string Value, int Consumed) ParseQuotedString(ReadOnlySpan<char> span, int lineNumber)
    {
        if (span.IsEmpty || span[0] != '"')
        {
            throw new ToonizerException($"Invalid quoted value on line {lineNumber}.");
        }

        var builder = new StringBuilder();
        var escape = false;

        for (var i = 1; i < span.Length; i++)
        {
            var c = span[i];
            if (escape)
            {
                builder.Append(ParseEscape(c, lineNumber));
                escape = false;
                continue;
            }

            if (c == '\\')
            {
                escape = true;
                continue;
            }

            if (c == '"')
            {
                return (builder.ToString(), i + 1);
            }

            builder.Append(c);
        }

        throw new ToonizerException($"Unterminated string on line {lineNumber}.");
    }

    private static string ParseKey(ref SpanReader reader, int lineNumber, out bool wasQuoted)
    {
        if (TryParseKey(ref reader, lineNumber, out var key, out _, out wasQuoted))
        {
            return key;
        }

        throw new ToonizerException($"Invalid key on line {lineNumber}.");
    }

    private static bool TryParseKey(ref SpanReader reader, int lineNumber, out string key, out int consumed, out bool wasQuoted)
    {
        consumed = 0;
        key = string.Empty;
        wasQuoted = false;

        if (reader.End)
        {
            return false;
        }

        if (reader.Current == '"')
        {
            var (value, length) = ParseQuotedString(reader.Remaining, lineNumber);
            key = value;
            consumed = length;
            wasQuoted = true;
            reader.Advance(length);
            return true;
        }

        if (!IsKeyStart(reader.Current))
        {
            return false;
        }

        var start = reader.Offset;
        reader.Advance();

        while (!reader.End && IsKeyPart(reader.Current))
        {
            reader.Advance();
        }

        consumed = reader.Offset - start;
        key = reader.Span.Slice(start, consumed).ToString();
        return true;
    }

    private static bool IsKeyStart(char c) => char.IsLetter(c) || c == '_';

    private static bool IsKeyPart(char c) => char.IsLetterOrDigit(c) || c == '_' || c == '.' || c == '-';

    private readonly record struct LineInfo(int Number, string Content, int Depth, bool IsBlank)
    {
        public int SourceIndex { get; init; }
    }

    private readonly record struct TokenSlice(string Value, bool WasQuoted)
    {
        public static TokenSlice Unquoted(string value) => new(value, false);
    }

    private sealed record ArrayHeader(string? Key, int Length, ToonDelimiter Delimiter, IReadOnlyList<FieldSpec> Fields, string InlineValues, int Depth, int LineNumber)
    {
        public int SourceIndex { get; set; }

        public char DelimiterSymbol => Delimiter.ToSymbol();
    }

    private readonly record struct FieldSpec(string Name, bool WasQuoted);

    private ref struct SpanReader
    {
        public SpanReader(ReadOnlySpan<char> span)
        {
            Span = span;
        }

        public ReadOnlySpan<char> Span { get; }
        public int Offset { get; private set; }
        public bool End => Offset >= Span.Length;
        public char Current => Span[Offset];
        public ReadOnlySpan<char> Remaining => Span[Offset..];

        public void Advance() => Advance(1);

        public void Advance(int length) => Offset = Math.Min(Span.Length, Offset + length);

        public ReadOnlySpan<char> ReadToEnd() => Remaining;

        public bool TryReadDigits(out ReadOnlySpan<char> slice)
        {
            var start = Offset;
            while (!End && char.IsDigit(Current))
            {
                Advance();
            }

            slice = Span[start..Offset];
            return slice.Length > 0;
        }
    }
}
