using System.Windows;
using CurveAlign.Core.Domain;

namespace CurveAlign.App.Views;

public partial class ConfirmationWindow : SmoothWindow
{
    public ConfirmationWindow(
        string message,
        string title,
        UiLanguage language)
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
    }

    private void Continue_Click(object sender, RoutedEventArgs e) =>
        DialogResult = true;
}
