using System.Windows;
using System.Windows.Controls;
using System.Reflection;
using System.IO;
using CurveAlign.App.Presentation;
using CurveAlign.Core.Domain;

namespace CurveAlign.App.Views;

public partial class SettingsWindow : Window
{
    private readonly MainViewModel _viewModel;

    public SettingsWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        Title = viewModel.L.Language == UiLanguage.ZhCn ? "软件设置" : "Settings";
        SelectTag(LanguageCombo, viewModel.Settings.UiLanguage.ToString());
        SelectTag(BackendCombo, viewModel.Settings.SmuBackend.ToString());
        AdvancedCheck.IsChecked = viewModel.Settings.AdvancedModeEnabled;
        SafetyDescription.Text = viewModel.L.Language == UiLanguage.ZhCn
            ? "语言更改将在下次启动生效。进阶模式不会跳过每轮真实硬件计算前的风险确认，也不会改变写后读回和恢复规则。"
            : "Language changes apply on the next launch. Advanced mode never removes the per-run risk confirmation, read-back verification, or restoration safeguards.";
        ChangelogViewer.Document = MarkdownDocumentRenderer.Render(
            ReadChangelog(viewModel.L.Language));
    }

    public void SelectTab(int index) => SettingsTabs.SelectedIndex = index;

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        var language = Enum.Parse<UiLanguage>(
            ((ComboBoxItem)LanguageCombo.SelectedItem).Tag.ToString()!,
            ignoreCase: true);
        var backend = Enum.Parse<SmuBackendKind>(
            ((ComboBoxItem)BackendCombo.SelectedItem).Tag.ToString()!,
            ignoreCase: true);
        await _viewModel.ApplySoftwareSettingsAsync(_viewModel.Settings with
        {
            UiLanguage = language,
            SmuBackend = backend,
            AdvancedModeEnabled = AdvancedCheck.IsChecked == true,
        });
        DialogResult = true;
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
