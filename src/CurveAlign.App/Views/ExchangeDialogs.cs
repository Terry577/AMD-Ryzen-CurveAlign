// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.Windows;
using CurveAlign.Core;
using CurveAlign.Infrastructure.Persistence;
using Microsoft.Win32;

namespace CurveAlign.App.Views;

internal static class ExchangeDialogs
{
    public static string? Choose(Window parent)
    {
        var dialog = new OpenFileDialog { Filter = "JSON (*.json)|*.json", CheckFileExists = true };
        return dialog.ShowDialog(parent) == true ? dialog.FileName : null;
    }

    public static void Export<T>(Window parent, string name, T record)
    {
        var dialog = new SaveFileDialog { FileName = name, Filter = "JSON (*.json)|*.json", OverwritePrompt = true };
        if (dialog.ShowDialog(parent) != true)
            return;
        try
        {
            var destination = Path.GetFullPath(dialog.FileName);
            if (destination.StartsWith(Path.GetFullPath(LocalPaths.Root) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Choose a location outside the application data directory.");
            LocalExchange.Export(destination, record);
        }
        catch (Exception error)
        {
            ShowError(parent, error);
        }
    }

    public static void ShowError(Window parent, Exception error) =>
        MessageBox.Show(parent, error.Message, ProductInfo.DisplayName, MessageBoxButton.OK, MessageBoxImage.Warning);
}
