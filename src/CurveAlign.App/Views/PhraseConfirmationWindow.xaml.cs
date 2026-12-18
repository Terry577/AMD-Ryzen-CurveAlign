// SPDX-License-Identifier: GPL-3.0-only
using System.Windows;
using CurveAlign.Core.Domain;

namespace CurveAlign.App.Views;

public partial class PhraseConfirmationWindow : SmoothWindow
{
    private readonly string _phrase;
    private readonly UiLanguage _language;

    public PhraseConfirmationWindow(
        string prompt,
        string phrase,
        string title,
        UiLanguage language)
    {
        InitializeComponent();
        _phrase = phrase;
        _language = language;
        Title = title;
        DialogTitle.Text = title;
        DialogHint.Text = language == UiLanguage.ZhCn
            ? "防止误触的最后一步"
            : "One final step to prevent accidental changes";
        PromptText.Text = prompt;
        CancelButton.Content = language == UiLanguage.ZhCn ? "取消" : "Cancel";
        ConfirmButton.Content = language == UiLanguage.ZhCn ? "确认继续" : "Continue";
    }

    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        if (string.Equals(PhraseInput.Text.Trim(), _phrase, StringComparison.Ordinal))
        {
            DialogResult = true;
            return;
        }
        ValidationText.Text = _language == UiLanguage.ZhCn
            ? "请输入完整的 I UNDERSTAND"
            : "Enter I UNDERSTAND exactly";
        ValidationText.Visibility = Visibility.Visible;
        PhraseInput.BorderBrush = FindResource("DangerBrush") as System.Windows.Media.Brush;
        PhraseInput.Focus();
        PhraseInput.SelectAll();
    }
}
