// SPDX-License-Identifier: GPL-3.0-only
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using CurveAlign.Calculation.Engine;

namespace CurveAlign.Infrastructure.Persistence;

public sealed record ImportedReference(string Digest, DateTimeOffset ImportedAt, ReferenceCurve Curve)
{
    public string Label => $"v{Curve.Version} · {Curve.CapturedAt.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)} · {Digest[..8]}";
}

public sealed partial class LocalHistory
{
    public static ImportedReference AddReference(string path, SiliconQualityCurveResolution current)
    {
        var bytes = LocalExchange.ReadBounded(path, 65536);
        var data = LocalExchange.ParseReference(bytes, current);
        var hash = Convert.ToHexString(SHA256.HashData(bytes));
        using var db = Open();
        Run(db, null, """
            INSERT INTO reference_sets VALUES($0,$1,$2,$3,$4) ON CONFLICT(digest) DO NOTHING
            """, hash, StandardFmaxLookup.NormalizeModel(data.CpuModel), data.StandardFmaxMhz,
            Timestamp(DateTimeOffset.UtcNow), bytes);
        return References(current).Single(x => x.Digest == hash);
    }

    public static IReadOnlyList<ImportedReference> References(SiliconQualityCurveResolution current)
    {
        ArgumentNullException.ThrowIfNull(current);
        using var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = """
            SELECT digest,imported,content FROM reference_sets
              WHERE model=$0 AND fmax=$1 AND length(content)<=65536 ORDER BY imported DESC
            """;
        command.Parameters.AddWithValue("$0", StandardFmaxLookup.NormalizeModel(current.CpuModel));
        command.Parameters.AddWithValue("$1", current.StandardFmaxMhz);
        using var rows = command.ExecuteReader();
        var items = new List<ImportedReference>();
        while (rows.Read())
        {
            var bytes = (byte[])rows[2];
            var hash = Convert.ToHexString(SHA256.HashData(bytes));
            if (hash != rows.GetString(0))
                continue;
            try
            {
                items.Add(new ImportedReference(hash, ReadInstant(rows, 1), LocalExchange.ParseReference(bytes, current)));
            }
            catch (Exception error) when (error is InvalidDataException or JsonException or FormatException)
            {
                // Incompatible core layout or damaged entry. It cannot become a hardware preset.
            }
        }
        return items;
    }

    public static void RemoveReference(string digest)
    {
        using var db = Open();
        Run(db, null, "DELETE FROM reference_sets WHERE digest=$0", digest);
    }
}
