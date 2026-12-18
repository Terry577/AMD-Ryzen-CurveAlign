// SPDX-License-Identifier: GPL-3.0-only
using System.Windows;
using CurveAlign.Core.Domain;

namespace CurveAlign.App.Views;

public partial class ConfirmationWindow : SmoothWindow
{
    public ConfirmationWindow(
        string message,
        string title,
        UiLanguage language,
        string? continueText = null,
        string? cancelText = null,
        string? hint = null)
    {
        InitializeComponent();
        Title = title;
        DialogTitle.Text = title;
        MessageText.Text = message;
        if (language == UiLanguage.ZhCn)
        {
            DialogHint.Text = "确认后继续当前操作";
            SafeDefaultText.Text = "默认选择  取消";
            CancelButton.Content = "取消";
            ContinueButton.Content = "继续";
        }
        else
        {
            DialogHint.Text = "Confirm to continue";
            SafeDefaultText.Text = "Default  Cancel";
            CancelButton.Content = "Cancel";
            ContinueButton.Content = "Continue";
        }
        if (!string.IsNullOrWhiteSpace(continueText))
            ContinueButton.Content = continueText;
        if (!string.IsNullOrWhiteSpace(cancelText))
            CancelButton.Content = cancelText;
        if (!string.IsNullOrWhiteSpace(hint))
            DialogHint.Text = hint;
    }

    internal bool FinishSearch { get; private set; }

    private void Finish_Click(object sender, RoutedEventArgs e)
    {
        FinishSearch = true;
        DialogResult = true;
    }

    private void Continue_Click(object sender, RoutedEventArgs e) =>
        DialogResult = true;
}
