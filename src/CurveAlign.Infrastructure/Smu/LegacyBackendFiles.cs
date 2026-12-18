// SPDX-License-Identifier: GPL-3.0-only
using System.Security.Cryptography;
using System.Text.Json;
using CurveAlign.Infrastructure.Persistence;

namespace CurveAlign.Infrastructure.Smu;

/// <summary>Only a locally prepared, explicitly selected Legacy backend may run.</summary>
public static class LegacyBackendFiles
{
    private const string Message =
        "Legacy 0.1.3 未安装或未通过校验。请切换到 Arca，或按 README 准备本地组件。\n" +
        "Legacy 0.1.3 is missing or invalid. Select Arca or prepare the local files as described in README.";
    private static readonly Dictionary<string, string> Expected = Load();

    private static Dictionary<string, string> Load()
    {
        using var stream = typeof(LegacyBackendFiles).Assembly
            .GetManifestResourceStream("CurveAlign.LegacyInputs.json")
            ?? throw new InvalidDataException("Missing Legacy input hashes.");
        return JsonSerializer.Deserialize<Dictionary<string, string>>(stream)
            ?? throw new InvalidDataException("Invalid Legacy input hashes.");
    }

    public static string Verify(string applicationRoot)
    {
        var directory = Path.Combine(Path.GetFullPath(applicationRoot), "local-backends", "legacy-0.1.3");
        MachineOnlyFileAcl.RejectReparsePoints(directory);
        if (!Directory.Exists(directory) ||
            Directory.EnumerateFileSystemEntries(directory).Count() != Expected.Count)
            throw new InvalidDataException(Message);
        foreach (var (name, expectedHash) in Expected)
        {
            var path = Path.Combine(directory, name);
            MachineOnlyFileAcl.RejectReparsePoints(path);
            if (!File.Exists(path))
                throw new InvalidDataException(Message);
            using var stream = File.OpenRead(path);
            if (stream.Length > 16 * 1024 * 1024 ||
                !string.Equals(Convert.ToHexString(SHA256.HashData(stream)), expectedHash,
                    StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException(Message);
        }
        return Path.Combine(directory, "ryzen-smu-cli.exe");
    }
}
