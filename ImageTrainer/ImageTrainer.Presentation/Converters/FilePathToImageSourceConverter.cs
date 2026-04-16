using System.Globalization;
using System.IO;
using System.Windows.Data;
using System.Windows.Media.Imaging;

namespace ImageTrainer.Presentation.Converters;

public sealed class FilePathToImageSourceConverter : IValueConverter
{
    public object? Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var decodeWidth = TryGetDecodeWidth(parameter);

        if (value is byte[] bytes)
        {
            return TryCreateBitmap(bytes, decodeWidth);
        }

        if (value is string filePath && !string.IsNullOrWhiteSpace(filePath))
        {
            return TryCreateBitmapFromPath(filePath, decodeWidth);
        }

        return null;
    }

    public object? ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return Binding.DoNothing;
    }

    private static int TryGetDecodeWidth(object parameter)
    {
        if (parameter is string raw && int.TryParse(raw, out var parsed) && parsed > 0)
        {
            return parsed;
        }

        return 0;
    }

    private static BitmapImage? TryCreateBitmapFromPath(string filePath, int decodeWidth)
    {
        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(filePath);
        }
        catch
        {
            return null;
        }

        if (!File.Exists(fullPath))
        {
            return null;
        }

        try
        {
            using var stream = new FileStream(
                fullPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);

            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            return TryCreateBitmap(memory.ToArray(), decodeWidth);
        }
        catch
        {
            return null;
        }
    }

    private static BitmapImage? TryCreateBitmap(byte[] source, int decodeWidth)
    {
        if (source.Length == 0)
        {
            return null;
        }

        try
        {
            using var memory = new MemoryStream(source, writable: false);
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            if (decodeWidth > 0)
            {
                bitmap.DecodePixelWidth = decodeWidth;
            }

            bitmap.StreamSource = memory;
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        catch
        {
            return null;
        }
    }
}
