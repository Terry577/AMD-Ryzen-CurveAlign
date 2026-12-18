// SPDX-License-Identifier: GPL-3.0-only
using System.Globalization;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace CurveAlign.App.Presentation;

public sealed class ComboBoxSelectionTextConverter : IMultiValueConverter
{
    public object Convert(
        object[] values,
        Type targetType,
        object parameter,
        CultureInfo culture)
    {
        if (values.Length == 0 ||
            values[0] is null ||
            ReferenceEquals(values[0], DependencyProperty.UnsetValue))
            return "";
        var selected = values[0];
        if (selected is ComboBoxItem item)
            return item.Content?.ToString() ?? "";
        var path = values.Length > 1 ? values[1]?.ToString() : null;
        if (!string.IsNullOrWhiteSpace(path))
        {
            var property = selected.GetType().GetProperty(
                path,
                BindingFlags.Instance | BindingFlags.Public);
            if (property is not null)
                return property.GetValue(selected)?.ToString() ?? "";
        }
        return selected.ToString() ?? "";
    }

    public object[] ConvertBack(
        object value,
        Type[] targetTypes,
        object parameter,
        CultureInfo culture) =>
        throw new NotSupportedException();
}
