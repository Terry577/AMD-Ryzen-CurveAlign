# Contributing to AMD Ryzen CurveAlign

By submitting changes, confirm that you have permission to contribute them under the license of the affected files. CurveAlign code is GPL-3.0-only. Preserve third-party terms and sources. Keep the CLI boundary, local-only operation, manual confirmations, CPU limits, readback, recovery behavior and bilingual UI. Do not include user data, machine identifiers, release binaries, driver payloads, credentials or private archives.

Start with the commands in [the build guide](Development.md) and [the source map](../SOURCE-ACCESS.md). Explain hardware coverage and any untested paths. For a hardware change, include a redacted report from an appropriate test system. Do not lower Windows protection to force driver loading.

## Updating distribution inputs

1. Review all new sources, upstream licenses and transitive dependencies. Use `dotnet restore --force-evaluate` on each affected project and review the resulting lock-file changes. Run `dotnet package list --project CurveAlign.sln --vulnerable --include-transitive` with current advisory data.
2. Review the actual win-x64 assets. `scripts/inputs.json` pins the downloaded input hashes, module hashes by host, data resources and original NuGet archives (SHA-512, base64). Do not replace those values automatically on failure. Preserve the copyright, full text, source URLs and rebuilding instructions for each applicable component.
3. For added or removed files, stage only reviewed files and run `python scripts/index_sources.py`. Review and stage the new list. Every listed file is included in the source release. Never use unreviewed private paths as build inputs.
4. Run the offline guard, the unchanged CLI tests, a clean build and package check. Verify the matching source ZIP can be unpacked and rebuilt. Keep all notices and corresponding source available with each distribution. See [SECURITY.md](SECURITY.md) before reporting sensitive issues.
