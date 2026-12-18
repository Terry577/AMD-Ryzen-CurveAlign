// SPDX-License-Identifier: GPL-3.0-only
using System.Windows;
using System.Windows.Media;
using CurveAlign.Core.Domain;

namespace CurveAlign.App.Views;

public enum NoticeKind
{
    Information,
    Error,
}

public partial class NoticeWindow : SmoothWindow
{
    public NoticeWindow(
        string message,
        string title,
        UiLanguage language,
        NoticeKind kind)
    {
        InitializeComponent();
        Title = title;
        DialogTitle.Text = title;
        MessageText.Text = message;
        var isError = kind == NoticeKind.Error;
        DialogHint.Visibility = Visibility.Collapsed;
        IconText.Text = isError ? "×" : "i";
        IconBackground.Background = Brush("#FFF1F0", "#EFF4FF", isError);
        IconBackground.BorderBrush = Brush("#F3B7B3", "#C5D6FF", isError);
        IconText.Foreground = Brush("#C43228", "#2563EB", isError);
        OkButton.Content = language == UiLanguage.ZhCn ? "确定" : "OK";
    }

    private static SolidColorBrush Brush(string error, string information, bool isError) =>
        new SolidColorBrush((Color)ColorConverter.ConvertFromString(
            isError ? error : information));
}
