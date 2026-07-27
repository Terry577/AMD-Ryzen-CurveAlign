using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CurveAlign.App.Presentation;
using CurveAlign.Core.Domain;

namespace CurveAlign.App.Views;

public sealed class PhraseConfirmationWindow : Window
{
    private readonly string _phrase;
    private readonly TextBox _input;

    public PhraseConfirmationWindow(
        string prompt,
        string phrase,
        string title,
        UiLanguage language)
    {
        _phrase = phrase;
        Title = title;
        Width = 470;
        Height = 205;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        var root = new Grid { Margin = new Thickness(20) };
        root.RowDefinitions.Add(new RowDefinition());
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(44) });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(48) });
        root.Children.Add(new TextBlock
        {
            Text = prompt,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
        });
        _input = new TextBox { VerticalContentAlignment = VerticalAlignment.Center };
        Grid.SetRow(_input, 1);
        root.Children.Add(_input);
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
        };
        var cancel = new Button
        {
            Content = language == UiLanguage.ZhCn ? "取消" : "Cancel",
            Width = 82,
            IsCancel = true,
        };
        var confirm = new Button
        {
            Content = language == UiLanguage.ZhCn ? "确认" : "Confirm",
            Width = 82,
            Margin = new Thickness(8, 0, 0, 0),
            IsDefault = true,
        };
        confirm.Click += Confirm_Click;
        buttons.Children.Add(cancel);
        buttons.Children.Add(confirm);
        Grid.SetRow(buttons, 2);
        root.Children.Add(buttons);
        Content = root;
    }

    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        if (string.Equals(_input.Text.Trim(), _phrase, StringComparison.Ordinal))
            DialogResult = true;
        else
            _input.BorderBrush = Brushes.Red;
    }
}

public sealed class CustomSamplingWindow : Window
{
    private readonly MainViewModel _viewModel;
    private readonly TextBox _interval;
    private readonly TextBox _settle;
    private readonly TextBox _window;
    private readonly TextBox _tolerance;

    public CustomSamplingWindow(MainViewModel viewModel)
    {
        _viewModel = viewModel;
        Title = viewModel.L.Language == UiLanguage.ZhCn
            ? "自定义采样参数"
            : "Custom sampling";
        Width = 460;
        Height = 350;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        var grid = FormGrid();
        _interval = AddField(grid, 0, "采样间隔 / Interval (ms)", viewModel.Settings.SampleIntervalMilliseconds);
        _settle = AddField(grid, 1, "稳定等待 / Settle (s)", viewModel.Settings.SettleTimeSeconds);
        _window = AddField(grid, 2, "采样窗口 / Window (s)", viewModel.Settings.SampleWindowSeconds);
        _tolerance = AddField(grid, 3, "匹配容差 / Tolerance (mV)", viewModel.Settings.VoltageToleranceV * 1000);
        AddButtons(grid, Save, viewModel.L.Language);
        Content = grid;
    }

    private void Save()
    {
        if (!int.TryParse(_interval.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var interval) ||
            !double.TryParse(_settle.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var settle) ||
            !double.TryParse(_window.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var window) ||
            !double.TryParse(_tolerance.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var tolerance) ||
            interval is < 10 or > 5000 || settle is < 0 or > 60 ||
            window is <= 0 or > 120 || tolerance is <= 0 or > 100)
        {
            MessageBox.Show(
                this,
                _viewModel.L.Language == UiLanguage.ZhCn
                    ? "自定义采样参数无效。"
                    : "Invalid custom sampling values.",
                "CurveAlign");
            return;
        }
        _viewModel.SetCustomSampling(interval, settle, window, tolerance);
        DialogResult = true;
    }

    private static Grid FormGrid()
    {
        var grid = new Grid { Margin = new Thickness(22) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(230) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        for (var row = 0; row < 4; row++)
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(52) });
        grid.RowDefinitions.Add(new RowDefinition());
        return grid;
    }

    private static TextBox AddField(Grid grid, int row, string label, object value)
    {
        var caption = new TextBlock
        {
            Text = label,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetRow(caption, row);
        grid.Children.Add(caption);
        var input = new TextBox
        {
            Text = Convert.ToString(value, CultureInfo.InvariantCulture),
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        Grid.SetRow(input, row);
        Grid.SetColumn(input, 1);
        grid.Children.Add(input);
        return input;
    }

    private static void AddButtons(Grid grid, Action save, UiLanguage language)
    {
        var panel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
        };
        var cancel = new Button
        {
            Content = language == UiLanguage.ZhCn ? "取消" : "Cancel",
            Width = 82,
            IsCancel = true,
        };
        var confirm = new Button
        {
            Content = language == UiLanguage.ZhCn ? "使用参数" : "Use parameters",
            Width = 82,
            Margin = new Thickness(8, 0, 0, 0),
            IsDefault = true,
        };
        confirm.Click += (_, _) => save();
        panel.Children.Add(cancel);
        panel.Children.Add(confirm);
        Grid.SetRow(panel, 4);
        Grid.SetColumnSpan(panel, 2);
        grid.Children.Add(panel);
    }
}

public sealed class CustomCoFloorWindow : Window
{
    private readonly MainViewModel _viewModel;
    private readonly TextBox _input;

    public CustomCoFloorWindow(MainViewModel viewModel)
    {
        _viewModel = viewModel;
        Title = viewModel.L.Language == UiLanguage.ZhCn
            ? "自定义负压下限"
            : "Custom CO floor";
        Width = 420;
        Height = 210;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        var grid = new Grid { Margin = new Thickness(22) };
        grid.RowDefinitions.Add(new RowDefinition());
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(48) });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(48) });
        grid.Children.Add(new TextBlock
        {
            Text = viewModel.L.Language == UiLanguage.ZhCn
                ? "负压下限（-50..-1）"
                : "CO floor (-50..-1)",
            VerticalAlignment = VerticalAlignment.Center,
        });
        _input = new TextBox
        {
            Text = viewModel.MinimumCoOffset.ToString(CultureInfo.InvariantCulture),
        };
        Grid.SetRow(_input, 1);
        grid.Children.Add(_input);
        var panel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        var cancel = new Button
        {
            Content = viewModel.L.Language == UiLanguage.ZhCn ? "取消" : "Cancel",
            Width = 82,
            IsCancel = true,
        };
        var save = new Button
        {
            Content = viewModel.L.Language == UiLanguage.ZhCn ? "使用下限" : "Use floor",
            Width = 82,
            Margin = new Thickness(8, 0, 0, 0),
            IsDefault = true,
        };
        save.Click += Save_Click;
        panel.Children.Add(cancel);
        panel.Children.Add(save);
        Grid.SetRow(panel, 2);
        grid.Children.Add(panel);
        Content = grid;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(_input.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ||
            value is < -50 or > -1)
        {
            MessageBox.Show(
                this,
                _viewModel.L.Language == UiLanguage.ZhCn
                    ? "负压下限必须在 -50 到 -1 之间。"
                    : "CO floor must be between -50 and -1.",
                "CurveAlign");
            return;
        }
        _viewModel.SetCustomCoFloor(value);
        DialogResult = true;
    }
}
