// SPDX-License-Identifier: GPL-3.0-only
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;

namespace CurveAlign.Infrastructure.Persistence;

public sealed partial class LocalHistory
{
    /// <summary>Take a consistent SQLite snapshot, independent of WAL/journal files.</summary>
    public static void Backup(string path)
    {
        LocalPaths.Prepare();
        RequireClear();
        var destination = Path.GetFullPath(path);
        if (destination.StartsWith(LocalPaths.Root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Choose a location outside the application data directory.");
        var scratch = Path.Combine(LocalPaths.Root, $"backup-{Guid.NewGuid():N}.sqlite3");
        var temp = destination + $".{Guid.NewGuid():N}.tmp";
        try
        {
            using (var source = Open())
            using (var copy = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = scratch,
                Pooling = false,
            }.ToString()))
            {
                copy.Open();
                source.BackupDatabase(copy);
                using var command = copy.CreateCommand();
                command.CommandText = "PRAGMA integrity_check";
                if (!string.Equals((string?)command.ExecuteScalar(), "ok", StringComparison.Ordinal))
                    throw new InvalidDataException("Backup database failed its integrity check.");
            }

            using (var archive = ZipFile.Open(temp, ZipArchiveMode.Create))
            {
                var sums = new StringBuilder();
                void Add(string file, string name)
                {
                    MachineOnlyFileAcl.RejectReparsePoints(file);
                    using var input = File.OpenRead(file);
                    var checksum = Convert.ToHexString(SHA256.HashData(input));
                    input.Position = 0;
                    using var entry = archive.CreateEntry(name, CompressionLevel.Fastest).Open();
                    input.CopyTo(entry);
                    sums.Append(checksum).Append("  ").AppendLine(name);
                }

                Add(scratch, "history.sqlite3");
                foreach (var item in new[] { "installation.key", "settings.json", "applied.cache", "boot.cache", "checkup.cache" })
                {
                    var file = Path.Combine(LocalPaths.Root, item);
                    if (File.Exists(file))
                        Add(file, item);
                }
                foreach (var name in new[] { "reports", "logs" })
                {
                    var folder = Path.Combine(LocalPaths.Root, name);
                    if (!Directory.Exists(folder))
                        continue;
                    MachineOnlyFileAcl.RejectReparsePoints(folder);
                    foreach (var file in Directory.EnumerateFiles(folder, "*", new EnumerationOptions
                    {
                        RecurseSubdirectories = true,
                        IgnoreInaccessible = false,
                        AttributesToSkip = FileAttributes.ReparsePoint,
                    }))
                        Add(file, Path.GetRelativePath(LocalPaths.Root, file).Replace('\\', '/'));
                }
                using var writer = new StreamWriter(archive.CreateEntry("SHA256SUMS").Open(), new UTF8Encoding(false));
                writer.Write(sums.ToString());
            }
            File.Move(temp, destination, overwrite: true);
        }
        finally
        {
            File.Delete(scratch);
            File.Delete(temp);
        }
    }
}
