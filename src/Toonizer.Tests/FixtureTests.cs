using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;
using Xunit.Abstractions;

namespace Toonizer.Tests;

public class FixtureTests
{
    private readonly ITestOutputHelper _output;

    public FixtureTests(ITestOutputHelper output)
    {
        _output = output;
    }

    public static IEnumerable<object[]> EncodeCases() =>
        LoadFixtures("encode").Select(test => new object[] { test });

    public static IEnumerable<object[]> DecodeCases() =>
        LoadFixtures("decode").Select(test => new object[] { test });

    [Theory]
    [MemberData(nameof(EncodeCases))]
    public void EncodeFixture(FixtureTestCase test)
    {
        var options = BuildEncodeOptions(test.Options);
        var input = test.Input?.DeepClone();

        if (test.ShouldError)
        {
            Assert.Throws<ToonizerException>(() => Toon.Encode(input, options));
            return;
        }

        var expected = test.Expected?.GetValue<string>() ?? string.Empty;
        var actual = Toon.Encode(input, options);
        if (!string.Equals(expected, actual, StringComparison.Ordinal))
        {
            _output.WriteLine($"Expected:{Environment.NewLine}{expected}");
            _output.WriteLine($"Actual:{Environment.NewLine}{actual}");
        }

        Assert.Equal(expected, actual);
    }

    [Theory]
    [MemberData(nameof(DecodeCases))]
    public void DecodeFixture(FixtureTestCase test)
    {
        var options = BuildDecodeOptions(test.Options);
        var input = test.Input?.GetValue<string>() ?? string.Empty;

        if (test.ShouldError)
        {
            Assert.Throws<ToonizerException>(() => Toon.Decode(input, options));
            return;
        }

        var expectedNode = test.Expected?.DeepClone();
        var actualNode = Toon.Decode(input, options);

        if (!JsonNode.DeepEquals(actualNode, expectedNode))
        {
            _output.WriteLine($"Expected:{Environment.NewLine}{expectedNode}");
            _output.WriteLine($"Actual:{Environment.NewLine}{actualNode}");
        }

        Assert.True(JsonNode.DeepEquals(actualNode, expectedNode), $"Expected: {expectedNode}\nActual: {actualNode}");
    }

    private static ToonEncodeOptions BuildEncodeOptions(JsonNode? optionsNode)
    {
        var options = new ToonEncodeOptions();
        if (optionsNode is not JsonObject obj)
        {
            return options;
        }

        if (obj.TryGetPropertyValue("indent", out var indentNode))
        {
            options.Indent = indentNode!.GetValue<int>();
        }

        if (obj.TryGetPropertyValue("delimiter", out var delimiterNode))
        {
            options.Delimiter = ParseDelimiter(delimiterNode!.GetValue<string>());
        }

        if (obj.TryGetPropertyValue("keyFolding", out var foldingNode))
        {
            options.KeyFolding = foldingNode!.GetValue<string>() switch
            {
                "safe" => KeyFoldingMode.Safe,
                _ => KeyFoldingMode.Off,
            };
        }

        if (obj.TryGetPropertyValue("flattenDepth", out var depthNode))
        {
            options.FlattenDepth = depthNode!.GetValue<int>();
        }

        return options;
    }

    private static ToonDecodeOptions BuildDecodeOptions(JsonNode? optionsNode)
    {
        var options = new ToonDecodeOptions();
        if (optionsNode is not JsonObject obj)
        {
            return options;
        }

        if (obj.TryGetPropertyValue("indent", out var indentNode))
        {
            options.Indent = indentNode!.GetValue<int>();
        }

        if (obj.TryGetPropertyValue("strict", out var strictNode))
        {
            options.Strict = strictNode!.GetValue<bool>();
        }

        if (obj.TryGetPropertyValue("expandPaths", out var expandNode))
        {
            options.ExpandPaths = expandNode!.GetValue<string>() switch
            {
                "safe" => PathExpansionMode.Safe,
                _ => PathExpansionMode.Off,
            };
        }

        return options;
    }

    private static ToonDelimiter ParseDelimiter(string value) => value switch
    {
        "\t" => ToonDelimiter.Tab,
        "|" => ToonDelimiter.Pipe,
        _ => ToonDelimiter.Comma,
    };

    private static IEnumerable<FixtureTestCase> LoadFixtures(string category)
    {
        var root = Path.Combine(AppContext.BaseDirectory, "spec", "fixtures", category);
        foreach (var file in Directory.EnumerateFiles(root, "*.json", SearchOption.AllDirectories))
        {
            var json = JsonNode.Parse(File.ReadAllText(file))!;
            var tests = json["tests"]!.AsArray();
            foreach (var test in tests)
            {
                yield return new FixtureTestCase(
                    Category: category,
                    Name: $"{Path.GetFileName(file)}::{test!["name"]!.GetValue<string>()}",
                    Input: test["input"],
                    Expected: test["expected"],
                    ShouldError: test["shouldError"]?.GetValue<bool>() ?? false,
                    Options: test["options"]);
            }
        }
    }

    public record FixtureTestCase(
        string Category,
        string Name,
        JsonNode? Input,
        JsonNode? Expected,
        bool ShouldError,
        JsonNode? Options);
}
