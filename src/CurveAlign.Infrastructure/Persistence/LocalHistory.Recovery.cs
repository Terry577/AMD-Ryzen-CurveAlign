// SPDX-License-Identifier: GPL-3.0-only
using System.Text.Json;

namespace CurveAlign.Infrastructure.Persistence;

public sealed partial class LocalHistory
{
    public static bool RequiresReview
    {
        get
        {
            MachineOnlyFileAcl.RejectReparsePoints(LocalPaths.Recovery);
            try
            {
                _ = File.GetAttributes(LocalPaths.Recovery);
                return true;
            }
            catch (FileNotFoundException)
            {
                return false;
            }
        }
    }

    public static void RequireClear()
    {
        if (RequiresReview)
            throw new InvalidOperationException("请先重新检测环境并核对中断记录。Run Detect environment to review the interrupted operation.");
    }

    public static void BeginVerifiedChange(
        string action, IReadOnlyDictionary<int, int>? expectedOffsets, int? expectedFmax,
        IReadOnlyDictionary<int, int>? observedOffsets, int? observedFmax)
    {
        if (expectedFmax != observedFmax ||
            (expectedOffsets is null) != (observedOffsets is null) ||
            (expectedOffsets is not null && observedOffsets is not null &&
             (expectedOffsets.Count != observedOffsets.Count ||
              expectedOffsets.Any(p => !observedOffsets.TryGetValue(p.Key, out var value) || value != p.Value))))
        {
            throw new InvalidOperationException(
                "硬件值已变化，请重新检测。Hardware values changed. Detect the environment again.");
        }
        BeginChange(action, observedOffsets, observedFmax);
    }

    public static void BeginChange(string action, IReadOnlyDictionary<int, int>? offsets, int? fmax)
    {
        RequireClear();
        using var stream = new FileStream(LocalPaths.Recovery, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        JsonSerializer.Serialize(stream, new
        {
            action,
            startedAt = DateTimeOffset.UtcNow,
            InitialHardware = new { Offsets = offsets, FmaxMhz = fmax },
        });
        stream.Flush(true);
    }

    public static void FinishChange() => File.Delete(LocalPaths.Recovery);

    public static string PreviousValues()
    {
        try
        {
            if (new FileInfo(LocalPaths.Recovery).Length > 65536)
                return "?";
            using var previous = JsonDocument.Parse(File.ReadAllBytes(LocalPaths.Recovery));
            return previous.RootElement.TryGetProperty("InitialHardware", out var initial)
                ? initial.GetRawText() : "?";
        }
        catch (JsonException)
        {
            return "?";
        }
    }

    // No hardware commands are replayed. A malformed or incomplete record stays in the archive.
    public static void ArchiveAfterReview()
    {
        if (!RequiresReview)
            return;
        using var db = Open();
        Run(db, null, "UPDATE sessions SET status='interrupted',finished=$0 WHERE status='running'",
            Timestamp(DateTimeOffset.UtcNow));
        File.Move(LocalPaths.Recovery, Path.Combine(LocalPaths.Root, $"reviewed-{Guid.NewGuid():N}.json"));
    }
}
