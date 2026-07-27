using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Navigation;
using System.Reflection;
using System.IO;
using System.Diagnostics;
using CurveAlign.App.Presentation;
using CurveAlign.Core.Domain;

namespace CurveAlign.App.Views;

public partial class SettingsWindow : SmoothWindow
{
    private readonly MainViewModel _viewModel;
    private bool _isSaving;
    private bool _closeAfterSave;

    public SettingsWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        Title = viewModel.L.Language == UiLanguage.ZhCn ? "软件设置" : "Settings";
        SelectTag(LanguageCombo, viewModel.Settings.UiLanguage.ToString());
        SelectTag(BackendCombo, viewModel.Settings.SmuBackend.ToString());
        AdvancedCheck.IsChecked = viewModel.Settings.AdvancedModeEnabled;
        var chinese = viewModel.L.Language == UiLanguage.ZhCn;
        AdvancedDescription.Text = chinese
            ? "启用后，切换硬件模式、开始计算和运行硬件写入自检时不再重复要求输入 I UNDERSTAND；每轮真实写入前的风险确认仍会保留。"
            : "Removes repeated I UNDERSTAND phrase prompts for Hardware Mode, alignment, and hardware write checks. The per-run risk confirmation remains.";
        SafetyDescription.Text = chinese
            ? "• CO 写入限制为 -50 到 0，并在每次写入后读回验证；FMax 仅由受支持的 Arca 后端控制。"
            : "• CO writes remain limited to -50 through 0 and are read back after every write. FMax is controlled only by the supported Arca backend.";
        RecoveryDescription.Text = chinese
            ? "• 程序仍能运行时会尝试恢复全核心 CO=0 和原始 FMax；硬锁、断电或内核崩溃后无法保证自动恢复。"
            : "• While the process can run, it attempts to restore all-core CO=0 and the original FMax. Recovery cannot be guaranteed after a hard lock, power loss, or kernel crash.";
        StorageDescription.Text = chinese
            ? "• 语言下次启动生效；切换 SMU 后端会退出硬件模式。设置保存到 settings.json，但不会保存硬件模式为开启。"
            : "• Language applies on restart; changing the SMU backend exits Hardware Mode. settings.json never persists Hardware Mode as enabled.";
        RiskDescription.Text = chinese
            ? "警告：进阶模式会减少一道防误触保护，但不会降低电压、FMax 写入、蓝屏、冻结、重启或数据丢失风险，也不提供稳定性认证。"
            : "Warning: Advanced mode removes one anti-misoperation layer. It does not reduce voltage/FMax write, crash, freeze, restart, or data-loss risk and does not provide stability certification.";
        ChangelogViewer.Document = MarkdownDocumentRenderer.Render(
            ReadChangelog(viewModel.L.Language));
    }

    public void SelectTab(int index) => SettingsTabs.SelectedIndex = index;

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
            var advancedEnabled = AdvancedCheck.IsChecked == true;
            if (advancedEnabled && !_viewModel.Settings.AdvancedModeEnabled)
            {
                var confirm = new ConfirmationWindow(
                    _viewModel.L.Language == UiLanguage.ZhCn
                        ? "进阶模式会减少 I UNDERSTAND 口令确认。\n它不会降低真实硬件写入、崩溃或数据丢失风险。"
                        : "Advanced mode removes repeated I UNDERSTAND phrase prompts.\nIt does not reduce hardware-write, crash, or data-loss risk.",
                    _viewModel.L.Language == UiLanguage.ZhCn
                        ? "确认启用进阶模式"
                        : "Enable advanced mode?",
                    _viewModel.L.Language)
                { Owner = this };
                if (confirm.ShowDialog() != true)
                    return;
            }
            await _viewModel.ApplySoftwareSettingsAsync(_viewModel.Settings with
            {
                UiLanguage = language,
                SmuBackend = backend,
                AdvancedModeEnabled = advancedEnabled,
            });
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
                SaveButton.IsEnabled = true;
            }
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_isSaving && !_closeAfterSave)
            e.Cancel = true;
    }

    private void ProjectLink_RequestNavigate(
        object sender,
        RequestNavigateEventArgs e)
    {
        Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
        e.Handled = true;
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
