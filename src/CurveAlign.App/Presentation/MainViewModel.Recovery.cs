// SPDX-License-Identifier: GPL-3.0-only
using CurveAlign.Core.Domain;
using CurveAlign.Infrastructure.Persistence;
using CurveAlign.Infrastructure.Smu;

namespace CurveAlign.App.Presentation;

public sealed partial class MainViewModel
{
    private async Task ReviewAfterInterruptionAsync(RyzenSmuCliBackend readOnlyProbe)
    {
        if (!LocalHistory.RequiresReview)
            return;
        var live = await readOnlyProbe.ReadHardwareStateAsync(CancellationToken.None);
        var offsets = string.Join(", ", live.Offsets.OrderBy(p => p.Key).Select(p => $"{p.Key}={p.Value}"));
        var previous = LocalHistory.PreviousValues();
        var chinese = L.Language == UiLanguage.ZhCn;
        var message = chinese
            ? $"上次操作中断，恢复结果未经核实。\n操作前记录\n{previous}\n\n当前只读检测\nCO  {offsets}\nFMax  {live.FmaxMhz} MHz\n\n请核对当前状态。确认后将归档中断记录，恢复手动操作。开机应用需要重新启用。本次核对不会写入 CPU。"
            : $"Recovery after an interrupted operation is unverified.\nPrevious record\n{previous}\n\nRead-only check\nCO  {offsets}\nFMax  {live.FmaxMhz} MHz\n\nConfirm only after reviewing these readings. This archives the record and allows manual operations. Enable startup again separately. No CPU values are written.";
        var disabled = _settings with { ApplySavedConfigurationAtStartup = false, ApplyFmaxAtStartup = false };
        await _settingsStore.SaveAsync(disabled, CancellationToken.None);
        _settings = disabled;
        if (await _interaction.ConfirmAsync(message, chinese ? "中断后核对硬件" : "Review interrupted operation"))
            LocalHistory.ArchiveAfterReview();
    }
}
