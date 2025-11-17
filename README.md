# Toonizer

Token-Oriented Object Notation (TOON) encoder/decoder for .NET. Toonizer consumes the official [TOON specification](spec) and mirrors the behaviour defined in `SPEC.md` so you can round-trip JSON-like data in a compact, indentation-based format.

## Features

- Encode any JSON-compatible CLR graph (objects, records, anonymous types, `JsonNode`) to deterministic TOON output.
- Decode TOON text into `JsonNode`, with strict validation, canonical number parsing, and optional dotted-path expansion.
- Full support for primitive, list, and tabular arrays, inline quoting rules, key folding/expansion, and delimiter scoping.
- Ships with the canonical fixture suite from the upstream spec to guarantee compatibility.

## Installation

The library is structured as a standard class library (`Toonizer/Toonizer.csproj`). You can reference it from another solution by adding a project reference, or pack it into a NuGet package if desired:

```bash
dotnet pack Toonizer/Toonizer.csproj
```

## Quick Start

```csharp
using System.Text.Json.Nodes;
using Toonizer;

var json = JsonNode.Parse("""{ "user": { "name": "Ada", "skills": ["math","ai"] } }""");
var toon = Toon.Encode(json);
// user.name: Ada
// user.skills[2]: math,ai

var roundTrip = Toon.Decode(toon);
Console.WriteLine(roundTrip); // {"user":{"name":"Ada","skills":["math","ai"]}}
```

### Encoder Options

```csharp
var options = new ToonEncodeOptions
{
    Indent = 4,
    Delimiter = ToonDelimiter.Pipe,
    KeyFolding = KeyFoldingMode.Safe,
    FlattenDepth = 3,
};

var text = Toon.Encode(myObject, options);
```

### Decoder Options

```csharp
var options = new ToonDecodeOptions
{
    Indent = 2,
    Strict = true,
    ExpandPaths = PathExpansionMode.Safe,
};

var node = Toon.Decode(inputText, options);
```

## Development

Clone the repo next to the TOON spec repo (`toon_spec`). Fixture JSON files are copied from `spec/fixtures` and enforced via tests.

```bash
dotnet test Toonizer.sln
```

The test harness (`Toonizer.Tests/FixtureTests.cs`) automatically loads every encode/decode fixture and reports any differences.

### Sample App

A small console app in `Toonizer.Examples` demonstrates basic encoding, key folding, and path-expansion decoding. Run it with:

```bash
dotnet run --project Toonizer.Examples
```

## Documentation & Spec

- Library API entry points live under `Toonizer/`.
- The working draft spec is vendored under `spec/` for reference.
- Additional contributor guidance is available in [CONTRIBUTING.md](CONTRIBUTING.md).

## License

The Toonizer library is released under the MIT License. See [LICENSE](https://github.com/toon-format/spec/blob/main/LICENSE) for upstream license information. If you publish this repo separately, include an MIT license file referencing the original authors.
