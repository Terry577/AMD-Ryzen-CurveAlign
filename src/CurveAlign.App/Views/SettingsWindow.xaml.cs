// SPDX-License-Identifier: GPL-3.0-only
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Windows;
using System.Windows.Controls;
using System.Reflection;
using System.IO;
using CurveAlign.App.Presentation;
using CurveAlign.Core;
using CurveAlign.Core.Domain;
using CurveAlign.Infrastructure.Persistence;

namespace CurveAlign.App.Views;

public partial class SettingsWindow : SmoothWindow
{
    private readonly MainViewModel _viewModel;
    private CurveAlign.Core.Configuration.ProductSettings? _imported;
    private bool _isSaving;
    private bool _closeAfterSave;

    public SettingsWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        WindowLayout.Fit(this, Width, Height, Width, Height);
        _viewModel = viewModel;
        Title = viewModel.L.Language == UiLanguage.ZhCn ? "软件设置" : "Settings";
        SelectTag(LanguageCombo, viewModel.Settings.UiLanguage.ToString());
        VersionText.Text = $"{ProductInfo.Version}";
        ProductNameText.Text = $"CurveAlign";
        var chinese = viewModel.L.Language == UiLanguage.ZhCn;
        const string arcaVersion = "0.5.0+curvealign.1";
        ArcaBackendItem.Content = chinese
            ? $"Arca {arcaVersion}（默认，支持 FMax 和重负载遥测）"
            : $"Arca {arcaVersion} (default, FMax and telemetry)";
        LegacyBackendItem.Content = chinese
            ? "Legacy 0.1.3（用户自备，不支持 FMax）"
            : "Legacy 0.1.3 (user supplied, no FMax)";
        BackendVersionText.Text = chinese
            ? $"Arca {arcaVersion} · Legacy 0.1.3 需另行准备"
            : $"Arca {arcaVersion} · Legacy 0.1.3 supplied separately";
        BackendSafetyText.Text =
            $"CurveAlign 提供轻负载 CO 调试和接近 Cinebench R23 多核压力水平的重负载稳定性辅助测试，不提供稳定性认证。重负载的 Vcore 与 Tctl/Tdie 遥测固定使用内嵌 Arca {arcaVersion}，即使计算/应用选择 Legacy 也不会切换。实时硬件调节只通过 SMU 临时应用，不写入 BIOS/NVRAM，但仍可能导致蓝屏、冻结、意外重启或数据丢失；使用前请保存所有工作。\n\n" +
            $"CurveAlign provides a light CO-tuning load and a heavy stability aid near Cinebench R23 multi-core pressure, not stability certification. Heavy-load Vcore and Tctl/Tdie telemetry is always provided by bundled Arca {arcaVersion} even when Legacy is selected for calculation/application. Live hardware tuning is temporary and does not write BIOS/NVRAM, but may still cause a BSOD, freeze, unexpected restart, or data loss.";
        SelectTag(BackendCombo, viewModel.Settings.SmuBackend.ToString());
        SelectTag(
            VoltageSourceCombo,
            viewModel.Settings.VoltageSource.ToString());
        AdvancedCheck.IsChecked = viewModel.Settings.AdvancedModeEnabled;
        CurveSweepCheck.IsChecked =
            viewModel.Settings.MeasureCurveSweep;
        CurveSweepCheck.Content = chinese ? "额外测量调校曲线" : "Measure tuning curves";
        CurveSweepDescription.Text = chinese
            ? "在本次对齐或极限搜索后，按 17 个频点、四种 CO 布局追加本地测量。每个 CCD 额外采集 136 个窗口。关闭不影响历史记录。"
            : "Measure four CO profiles at 17 frequencies after alignment or limit search. Adds 136 measurement windows per CCD. Existing results remain available.";
        AdvancedDescription.Text = chinese
            ? "启用后，开始计算、运行调节自检、应用结果和启用开机应用时不再重复要求输入 I UNDERSTAND；每次实际操作前的风险确认仍会保留。"
            : "Removes repeated I UNDERSTAND phrase prompts when starting calculations, running tuning checks, applying results, or enabling startup application. The confirmation before each actual operation remains.";
        SafetyDescription.Text = chinese
            ? "• 计算与用户配置的 CO 限制为 -50 到 0，并在每次写入后读回验证；测试前已有的每核 CO 会单独保存。"
            : "• Calculated and user-configured CO targets remain limited to -50 through 0 and are verified after every write; each pre-run CO value is saved separately.";
        RecoveryDescription.Text = chinese
            ? "计算结束恢复原 CO。有效完成恢复标准 FMax，取消或失败恢复原 FMax。断电或系统崩溃时可能无法恢复。"
            : "Restore original CO. Valid results restore standard FMax. Cancellation or failure restores the original FMax. A crash or power loss can prevent recovery.";
        StorageDescription.Text = chinese
            ? "配置、曲线和报告只保存在本机。切换语言会重启应用，切换后端会重新检测。"
            : "Configurations, curves and reports stay on this PC. Changing language restarts the app. Changing backend reruns detection.";
        RiskDescription.Text = chinese
            ? "警告：进阶模式会减少一道防误触保护，但不会降低电压、FMax 写入、蓝屏、冻结、重启或数据丢失风险，也不提供稳定性认证。"
            : "Warning: Advanced mode removes one anti-misoperation layer. It does not reduce voltage/FMax write, crash, freeze, restart, or data-loss risk and does not provide stability certification.";
        ChangelogViewer.Document = MarkdownDocumentRenderer.Render(
            ReadChangelog(viewModel.L.Language));
        if (viewModel.IsScreenshotMode)
            SaveButton.IsEnabled = false;
    }

    public void SelectTab(int index) => SettingsTabs.SelectedIndex = index;

    private void History_Visible(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is true && _viewModel is not null)
            RefreshHistory();
    }

    private void History_Refresh(object sender, RoutedEventArgs e) => RefreshHistory();

    private bool CanManageHistory => !_isSaving && _viewModel.IsIdle && !_viewModel.IsScreenshotMode;

    private void RefreshHistory()
    {
        if (!CanManageHistory)
            return;
        try
        {
            HistoryList.ItemsSource = LocalHistory.ListSessions();
            HistoryList.SelectedIndex = 0;
            if (HistoryList.SelectedItem is null)
                HistoryStatus.Text = "暂无计算历史 / No runs yet";
        }
        catch (Exception error)
        {
            HistoryStatus.Text = error.Message;
        }
    }

    private void History_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (HistoryList.SelectedItem is SessionSummary item)
            HistoryStatus.Text = $"{item.Model} · {item.Algorithm ?? "—"} · {item.Catalog ?? "—"}  {item.Error}\n" +
                (_viewModel.L.Language == UiLanguage.ZhCn
                    ? $"检查点 {item.Checkpoints} · 关联配置 {item.LinkedProfiles} · 已核实恢复频率 {item.RestoredFmaxMhz?.ToString(System.Globalization.CultureInfo.CurrentCulture) ?? "—"} MHz"
                    : $"{item.Checkpoints} checkpoints · {item.LinkedProfiles} linked profiles · verified FMax {item.RestoredFmaxMhz?.ToString(System.Globalization.CultureInfo.CurrentCulture) ?? "—"} MHz");
    }

    private async void History_Export(object sender, RoutedEventArgs e)
    {
        if (!CanManageHistory || HistoryList.SelectedItem is not SessionSummary item)
            return;
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            FileName = $"CurveAlign-{item.Started:yyyyMMdd-HHmmss}.zip",
            Filter = "ZIP (*.zip)|*.zip",
            OverwritePrompt = true,
        };
        if (dialog.ShowDialog(this) != true)
            return;
        _isSaving = true;
        SaveButton.IsEnabled = HistoryList.IsEnabled = false;
        HistoryStatus.Text = "导出中… / Exporting…";
        try
        {
            var path = dialog.FileName;
            await Task.Run(() => MainViewModel.ExportHistoryAsync(item.Id, path));
            HistoryStatus.Text = "已保存 / Saved   " + path;
        }
        catch (Exception error)
        {
            HistoryStatus.Text = error.Message;
        }
        finally
        {
            _isSaving = false;
            SaveButton.IsEnabled = HistoryList.IsEnabled = true;
        }
    }

    private void History_Delete(object sender, RoutedEventArgs e)
    {
        if (!CanManageHistory || HistoryList.SelectedItem is not SessionSummary item)
            return;
        var dialog = new ConfirmationWindow(_viewModel.L.Language == UiLanguage.ZhCn
            ? $"永久删除 {item.LocalStart} 的 {item.Model} 计算、采样与 {item.Checkpoints} 个检查点？保留 {item.LinkedProfiles} 条关联配置、其他已存配置、开机设置与独立报告文件。"
            : $"Permanently delete the run, samples and {item.Checkpoints} checkpoints for {item.Model} at {item.LocalStart}? All saved profiles ({item.LinkedProfiles} linked), startup settings and separate report files remain.",
            "CurveAlign", _viewModel.L.Language) { Owner = this };
        if (dialog.ShowDialog() != true)
            return;
        try
        {
            LocalHistory.DeleteSession(item.Id);
            RefreshHistory();
        }
        catch (Exception error)
        {
            HistoryStatus.Text = error.Message;
        }
    }

    private async void Backup_Click(object sender, RoutedEventArgs e)
    {
        if (!_viewModel.IsIdle || _viewModel.IsScreenshotMode || _isSaving)
            return;
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            FileName = $"CurveAlign-backup-{DateTime.Now:yyyyMMdd-HHmmss}.zip",
            Filter = "ZIP (*.zip)|*.zip",
            OverwritePrompt = true,
        };
        if (dialog.ShowDialog(this) != true)
            return;
        _isSaving = true;
        BackupButton.IsEnabled = SaveButton.IsEnabled = false;
        BackupStatus.Text = "备份中… / Saving…";
        try
        {
            var path = dialog.FileName;
            await Task.Run(() => LocalHistory.Backup(path));
            BackupStatus.Text = "已保存 / Saved   " + path;
        }
        catch (Exception error)
        {
            BackupStatus.Text = error.Message;
        }
        finally
        {
            _isSaving = false;
            BackupButton.IsEnabled = SaveButton.IsEnabled = true;
        }
    }

    private void Import_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel.IsScreenshotMode || _isSaving)
            return;
        try
        {
            var path = ExchangeDialogs.Choose(this);
            if (path is null)
                return;
            var settings = _viewModel.PreviewPreferences(path);
            var summary = _viewModel.L.Language == UiLanguage.ZhCn
                ? "将载入语言、采样、负载、极限搜索、后端和 CO 偏好。下方为核对后的排序及传感器，请确认与当前硬件一致。点击保存才会生效。"
                : "Review language, sampling, workload, limit search, backend and CO preferences. Verify ranking and sensor before saving.";
            if (new ConfirmationWindow(
                $"{summary}\n\n{settings.UiLanguage} · {settings.SmuBackend} · {settings.VoltageSource}\n{settings.SamplingPreset} · CO {settings.MinimumCoOffset} · Limit {settings.EnableVoltageLimitTest}\n{string.Join(", ", settings.CoreRanking)}\n{settings.SelectedSensorName}",
                "CurveAlign", _viewModel.L.Language)
            { Owner = this }.ShowDialog() != true)
                return;
            _imported = settings;
            SelectTag(LanguageCombo, settings.UiLanguage.ToString());
            SelectTag(BackendCombo, settings.SmuBackend.ToString());
            SelectTag(VoltageSourceCombo, settings.VoltageSource.ToString());
        }
        catch (Exception error)
        {
            ExchangeDialogs.ShowError(this, error);
        }
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_isSaving)
            return;
        _isSaving = true;
        SettingsTabs.IsEnabled = false;
        CancelButton.IsEnabled = false;
        SaveButton.IsEnabled = false;
        try
        {
            var language = Enum.Parse<UiLanguage>(
                ((ComboBoxItem)LanguageCombo.SelectedItem).Tag.ToString()!,
                ignoreCase: true);
            var backend = Enum.Parse<SmuBackendKind>(
                ((ComboBoxItem)BackendCombo.SelectedItem).Tag.ToString()!,
                ignoreCase: true);
            var voltageSource = Enum.Parse<VoltageSourceKind>(
                ((ComboBoxItem)VoltageSourceCombo.SelectedItem).Tag.ToString()!,
                ignoreCase: true);
            var advancedEnabled = AdvancedCheck.IsChecked == true;
            if (advancedEnabled && !_viewModel.Settings.AdvancedModeEnabled)
            {
                var confirm = new ConfirmationWindow(
                    _viewModel.L.Language == UiLanguage.ZhCn
                        ? "进阶模式会减少 I UNDERSTAND 口令确认。\n它不会降低实时硬件调节、崩溃或数据丢失风险。"
                        : "Advanced mode removes repeated I UNDERSTAND phrase prompts.\nIt does not reduce live-tuning, crash, or data-loss risk.",
                    _viewModel.L.Language == UiLanguage.ZhCn
                        ? "确认启用进阶模式"
                        : "Enable advanced mode?",
                    _viewModel.L.Language)
                { Owner = this };
                if (confirm.ShowDialog() != true)
                    return;
            }
            var restartForLanguage =
                await _viewModel.ApplySoftwareSettingsAsync((_imported ?? _viewModel.Settings) with
                {
                    UiLanguage = language,
                    SmuBackend = backend,
                    VoltageSource = voltageSource,
                    AdvancedModeEnabled = advancedEnabled,
                    MeasureCurveSweep =
                        CurveSweepCheck.IsChecked == true,
                }, importing: _imported is not null);
            if (restartForLanguage)
            {
                _closeAfterSave = true;
                try
                {
                    ((global::CurveAlign.App.App)Application.Current)
                        .RestartInteractively();
                }
                catch (Exception exception)
                {
                    _closeAfterSave = false;
                    throw new InvalidOperationException(
                        _viewModel.L.Format(
                            "language_restart_failed",
                            exception.Message),
                        exception);
                }
                return;
            }
            _closeAfterSave = true;
            Close();
        }
        catch (Exception exception)
        {
            var dialog = new NoticeWindow(
                exception.Message,
                _viewModel.L["error"],
                _viewModel.L.Language,
                NoticeKind.Error)
            { Owner = this };
            _ = dialog.ShowDialog();
        }
        finally
        {
            _isSaving = false;
            if (IsLoaded)
            {
                SettingsTabs.IsEnabled = true;
                CancelButton.IsEnabled = true;
                SaveButton.IsEnabled = !_viewModel.IsScreenshotMode;
            }
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_isSaving && !_closeAfterSave)
            e.Cancel = true;
    }

    private static void SelectTag(ComboBox comboBox, string value)
    {
        comboBox.SelectedItem = comboBox.Items
            .OfType<ComboBoxItem>()
            .First(item => string.Equals(
                item.Tag?.ToString(),
                value,
                StringComparison.OrdinalIgnoreCase));
    }

    private void OpenLicense_Click(object sender, RoutedEventArgs e) =>
        CreateLicenseWindow().ShowDialog();

    internal Window CreateLicenseWindow(int selectedTab = 0)
    {
        var chinese = _viewModel.L.Language == UiLanguage.ZhCn;
        var tabs = new TabControl { Margin = new Thickness(12) };
        foreach (var (resource, label) in new[]
                 {
                     ("LICENSE", "GPL-3.0-only"),
                     ("Notices", chinese ? "第三方许可" : "Third-party notices"),
                     ("SourceAccess", chinese ? "源码与重建" : "Source and build")
                 })
        {
            using var input = Assembly.GetExecutingAssembly()
                .GetManifestResourceStream($"CurveAlign.{resource}")
                ?? throw new InvalidDataException($"Missing embedded document: {resource}");
            using var reader = new StreamReader(input);
            var text = new TextBox
            {
                Text = reader.ReadToEnd(),
                IsReadOnly = true,
                TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Padding = new Thickness(14)
            };
            tabs.Items.Add(new TabItem { Header = label, Content = text });
        }
        tabs.SelectedIndex = selectedTab;
        return new SmoothWindow
        {
            Title = chinese ? "CurveAlign · 许可、无担保声明与源码" : "CurveAlign · Licenses, warranty and source",
            Owner = this,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Width = Math.Min(840, SystemParameters.WorkArea.Width * 0.9),
            Height = Math.Min(660, SystemParameters.WorkArea.Height * 0.9),
            Content = tabs
        };
    }

    private static string ReadChangelog(UiLanguage language)
    {
        var resource = language == UiLanguage.ZhCn
            ? "CurveAlign.CHANGELOG.md"
            : "CurveAlign.CHANGELOG.en.md";
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource);
        if (stream is null)
            return language == UiLanguage.ZhCn ? "更新日志不可用。" : "Changelog unavailable.";
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
