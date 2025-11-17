# Contributing to Toonizer

Thanks for helping improve Toonizer! The project mirrors the canonical TOON specification, so every change must remain compliant with the fixtures in `spec/fixtures`. Follow the guidelines below to keep contributions consistent.

## Getting Started

1. Install [.NET SDK 8.0](https://dotnet.microsoft.com/download).
2. Ensure the spec repository (`toon_spec`) exists adjacent to this repo so you can consult `SPEC.md` when implementing behaviour.
3. Restore packages and run the test suite:

   ```bash
   dotnet restore Toonizer.sln
   dotnet test Toonizer.sln
   ```

## Development Workflow

- **Coding style**: Follow standard .NET conventions (file-scoped namespaces, expression-bodied members when readable). Prefer explicit helper methods instead of large regions of inline logic.
- **Documentation**: Keep XML documentation summaries up-to-date for public APIs. Update `README.md` with any noteworthy options or behaviours.
- **Fixtures**: When the spec adds/updates fixtures, copy them into `spec/fixtures/**` and ensure `FixtureTests` stays green.
- **Testing**: Add targeted unit tests or extend the fixture suite when implementing new scenarios. Always run `dotnet test Toonizer.sln` before opening a PR.

## Pull Requests

- Describe the intent and list any spec sections that motivated the change.
- Include before/after output in the PR description if the change affects encoding/decoding.
- Keep commits focused; avoid mixing refactors with behavioural changes unless necessary.

## Reporting Issues

When opening an issue, please include:

- The TOON snippet or JSON input that reproduces the bug.
- The expected vs. actual result.
- The spec version/section (if applicable) and whether you were encoding or decoding.

Happy hacking! 🎵
