// SPDX-License-Identifier: GPL-3.0-only
using System.Windows;
using System.Windows.Controls;
using CurveAlign.App.Presentation;

namespace CurveAlign.App.Views;

public partial class ResultApplicationSourceView : UserControl
{
    public ResultApplicationSourceView(ResultApplicationViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }

    private async void Import_Click(object sender, RoutedEventArgs e)
    {
        var window = Window.GetWindow(this);
        try
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Filter = "CurveAlign JSON (*.json)|*.json",
                CheckFileExists = true,
                Multiselect = true,
            };
            if (dialog.ShowDialog(window) == true)
                await ((ResultApplicationViewModel)DataContext).ImportResultAsync(dialog.FileNames);
        }
        catch (Exception error)
        {
            ExchangeDialogs.ShowError(window, error);
        }
    }

    private async void Rename_Click(object sender, RoutedEventArgs e)
    {
        var window = Window.GetWindow(this);
        var model = (ResultApplicationViewModel)DataContext;
        if (!model.CanDeleteLocalConfiguration)
            return;
        var dialog = new Window
        {
            Title = model.L["rename"],
            Owner = window,
            SizeToContent = SizeToContent.WidthAndHeight,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        var panel = new StackPanel { Margin = new Thickness(20) };
        var name = new TextBox { Width = 350, MaxLength = 80, Text = model.SelectedCandidate?.Candidate.ConfigurationName ?? "" };
        var save = new Button { Content = model.L["rename"], Margin = new Thickness(0, 12, 0, 0), IsDefault = true };
        save.Click += (_, _) => dialog.DialogResult = true;
        panel.Children.Add(name);
        panel.Children.Add(save);
        dialog.Content = panel;
        dialog.Loaded += (_, _) => { name.Focus(); name.SelectAll(); };
        try
        {
            if (dialog.ShowDialog() == true)
                await model.RenameAsync(name.Text.Trim());
        }
        catch (Exception error)
        {
            ExchangeDialogs.ShowError(window, error);
        }
    }
}
