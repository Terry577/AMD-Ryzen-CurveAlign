// SPDX-License-Identifier: GPL-3.0-only
using System.Windows;
using CurveAlign.Core;
using CurveAlign.Infrastructure.Persistence;
using CurveAlign.App.Presentation;

namespace CurveAlign.App.Views;

public partial class SiliconQualityCurveWindow : SmoothWindow, IDisposable
{
    private readonly SiliconQualityCurveViewModel _viewModel;
    private bool _disposed;

    public SiliconQualityCurveWindow(MainViewModel host)
    {
        InitializeComponent();
        WindowLayout.Fit(this, Width, Height, MinWidth, MinHeight);
        _viewModel = new SiliconQualityCurveViewModel(host);
        DataContext = _viewModel;
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e) =>
        await _viewModel.InitializeAsync();

    private void Compare_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (_viewModel.AllowExchange && ExchangeDialogs.Choose(this) is { } file)
                ReferencesBox.SelectedItem = _viewModel.CompareReference(file);
        }
        catch (Exception error)
        {
            ExchangeDialogs.ShowError(this, error);
        }
    }

    private void Reference_Changed(object sender, System.Windows.Controls.SelectionChangedEventArgs e) =>
        _viewModel?.ShowReference(ReferencesBox.SelectedItem as ImportedReference);

    private async void DeleteReference_Click(object sender, RoutedEventArgs e)
    {
        if (!_viewModel.AllowExchange || ReferencesBox.SelectedItem is not ImportedReference entry)
            return;
        var confirm = new ConfirmationWindow($"删除只读参考？ / Delete reference?\n{entry.Label}",
            ProductInfo.DisplayName, _viewModel.L.Language) { Owner = this };
        if (confirm.ShowDialog() != true)
            return;
        try
        {
            LocalHistory.RemoveReference(entry.Digest);
            await _viewModel.InitializeAsync();
        }
        catch (Exception error)
        {
            ExchangeDialogs.ShowError(this, error);
        }
    }

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        if (!_viewModel.AllowExchange)
            return;
        if (_viewModel.Data is not { Current: { } latest } data)
        {
            MessageBox.Show(this, _viewModel.L["silicon_quality_no_current"], ProductInfo.DisplayName);
            return;
        }
        ExchangeDialogs.Export(this, "CurveAlign-reference.json",
            new ReferenceCurve(1, data.CpuModel, data.StandardFmaxMhz, CurveGrid.ZeroOffsetPhase,
                data.LatestAt!.Value, data.CcdLayout!, latest.Points));
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_Closed(object sender, EventArgs e) => Dispose();

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _viewModel.Dispose();
        GC.SuppressFinalize(this);
    }
}
