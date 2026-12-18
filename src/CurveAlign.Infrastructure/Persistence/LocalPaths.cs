// SPDX-License-Identifier: GPL-3.0-only
using System.Security.Cryptography;

namespace CurveAlign.Infrastructure.Persistence;

public static class LocalPaths
{
    public static string Root { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        "CurveAlign", "Local");
    public static string Recovery => Path.Combine(Root, "recovery.pending");
    public static string LastApplied => Path.Combine(Root, "applied.cache");
    public static string Boot => Path.Combine(Root, "boot.cache");
    public static string Settings => Path.Combine(Root, "settings.json");
    public static bool ValidKey(string? value) =>
        value is { Length: 64 } && value.All(Uri.IsHexDigit);

    private static readonly Lazy<string> LocalKey = new(() =>
    {
        Prepare();
        var path = Path.Combine(Root, "installation.key");
        MachineOnlyFileAcl.RejectReparsePoints(path);
        if (!File.Exists(path))
        {
            var tmp = path + "." + Guid.NewGuid().ToString("N");
            File.WriteAllText(tmp, Convert.ToHexString(RandomNumberGenerator.GetBytes(32)));
            MachineOnlyFileAcl.Apply(tmp);
            File.Move(tmp, path);
        }
        var key = File.ReadAllText(path);
        return ValidKey(key) ? key : throw new InvalidDataException("Invalid local settings key.");
    });
    public static string Installation => LocalKey.Value;

    public static void Prepare()
    {
        MachineOnlyFileAcl.RejectReparsePoints(Root);
        Directory.CreateDirectory(Root);
        MachineOnlyFileAcl.Apply(Root);
        MachineOnlyFileAcl.RejectReparsePoints(Root);
    }
}
