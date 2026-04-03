using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace ImageTrainer.Presentation.Converters;

public sealed class StringNullOrWhiteSpaceToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var isEmpty = string.IsNullOrWhiteSpace(value as string);
        var invert = parameter is string text &&
                     text.Equals("Invert", StringComparison.OrdinalIgnoreCase);

        if (invert)
        {
            isEmpty = !isEmpty;
        }

        return isEmpty ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return Binding.DoNothing;
    }
}


