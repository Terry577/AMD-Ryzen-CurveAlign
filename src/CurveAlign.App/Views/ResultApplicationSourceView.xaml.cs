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
}
