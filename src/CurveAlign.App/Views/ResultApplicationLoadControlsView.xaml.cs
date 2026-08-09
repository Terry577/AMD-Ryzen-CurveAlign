using System.Windows.Controls;
using CurveAlign.App.Presentation;

namespace CurveAlign.App.Views;

public partial class ResultApplicationLoadControlsView : UserControl
{
    public ResultApplicationLoadControlsView(
        ResultApplicationViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }
}
