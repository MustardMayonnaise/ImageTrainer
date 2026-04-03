using ImageTrainer.Models;
using ImageTrainer.Services.Interfaces;
using OpenCvSharp;
using Serilog;

namespace ImageTrainer.Services.Implementations;

public sealed class OfflineAugmentationService : IOfflineAugmentationService
{
    public IReadOnlyList<string> CreateAugmentedImages(
        string sourceImagePath,
        string outputDirectory,
        string outputFileStem,
        string extension,
        AugmentationSettings settings)
    {
        if (!settings.Enabled || settings.Options.Count == 0 || !File.Exists(sourceImagePath))
        {
            return [];
        }

        Directory.CreateDirectory(outputDirectory);
        var normalizedExtension = string.IsNullOrWhiteSpace(extension) ? ".png" : extension;
        var createdPaths = new List<string>();

        using var source = Cv2.ImRead(sourceImagePath, ImreadModes.Color);
        if (source.Empty())
        {
            return createdPaths;
        }

        foreach (var option in settings.Options
                     .Where(x => x.Enabled && x.Probability > 0)
                     .OrderBy(x => x.Order))
        {
            using var transformed = ApplyOption(source, option);
            if (transformed.Empty())
            {
                continue;
            }

            var suffix = NormalizeName(option.Name);
            if (string.IsNullOrWhiteSpace(suffix))
            {
                suffix = $"opt{option.Order:D2}";
            }

            var fileName = $"{outputFileStem}_aug_{suffix}_{option.Order:D2}{normalizedExtension}";
            var outputPath = Path.Combine(outputDirectory, fileName);
            outputPath = EnsureUniquePath(outputPath);

            if (Cv2.ImWrite(outputPath, transformed))
            {
                createdPaths.Add(outputPath);
            }
        }

        Log.Debug("Offline augmentation completed. Source={Source} OutputCount={Count}", sourceImagePath, createdPaths.Count);

        return createdPaths;
    }

    private static Mat ApplyOption(Mat source, AugmentationOption option)
    {
        var name = NormalizeName(option.Name);
        var strength = Math.Clamp(option.Strength, 0.0, 1.0);

        return name switch
        {
            "rotation" or "rotate" => Rotate(source, strength),
            "fliphorizontal" or "horizontalflip" => Flip(source, FlipMode.Y),
            "flipvertical" or "verticalflip" => Flip(source, FlipMode.X),
            "translatex" => TranslateX(source, strength),
            "translatey" => TranslateY(source, strength),
            "scale" => Scale(source, strength),
            "brightness" => Brightness(source, strength),
            "contrast" => Contrast(source, strength),
            "gamma" => Gamma(source, strength),
            "hueshift" => HueShift(source, strength),
            "saturation" => Saturation(source, strength),
            "blur" or "gaussianblur" => Blur(source, strength),
            "sharpen" => Sharpen(source, strength),
            "noise" or "gaussiannoise" => Noise(source, strength),
            "clahe" => Clahe(source, strength),
            "cutout" => Cutout(source, strength),
            _ => new Mat()
        };
    }

    private static Mat Rotate(Mat source, double strength)
    {
        var angleRange = 8.0 + (strength * 28.0);
        var angle = RandomSigned(angleRange);
        var center = new Point2f(source.Width / 2f, source.Height / 2f);
        using var matrix = Cv2.GetRotationMatrix2D(center, angle, 1.0);
        var destination = new Mat();
        Cv2.WarpAffine(source, destination, matrix, source.Size(), InterpolationFlags.Linear, BorderTypes.Reflect101);
        return destination;
    }

    private static Mat Flip(Mat source, FlipMode mode)
    {
        var destination = new Mat();
        Cv2.Flip(source, destination, mode);
        return destination;
    }

    private static Mat TranslateX(Mat source, double strength)
    {
        var maxShift = source.Width * (0.05 + (0.25 * strength));
        var shift = RandomSigned(maxShift);
        return WarpAffine(source, 1.0, 0.0, shift, 0.0, 1.0, 0.0);
    }

    private static Mat TranslateY(Mat source, double strength)
    {
        var maxShift = source.Height * (0.05 + (0.25 * strength));
        var shift = RandomSigned(maxShift);
        return WarpAffine(source, 1.0, 0.0, 0.0, 0.0, 1.0, shift);
    }

    private static Mat Scale(Mat source, double strength)
    {
        var centerX = source.Width / 2.0;
        var centerY = source.Height / 2.0;
        var scaleVariation = 0.15 + (0.35 * strength);
        var scale = 1.0 + RandomSigned(scaleVariation);
        return WarpAffine(
            source,
            scale,
            0.0,
            (1.0 - scale) * centerX,
            0.0,
            scale,
            (1.0 - scale) * centerY);
    }

    private static Mat Brightness(Mat source, double strength)
    {
        var beta = RandomSigned(25.0 + (75.0 * strength));
        var destination = new Mat();
        source.ConvertTo(destination, -1, 1.0, beta);
        return destination;
    }

    private static Mat Contrast(Mat source, double strength)
    {
        var alpha = 1.0 + RandomSigned(0.15 + (0.85 * strength));
        var destination = new Mat();
        source.ConvertTo(destination, -1, alpha, 0.0);
        return destination;
    }

    private static Mat Gamma(Mat source, double strength)
    {
        var gamma = Math.Clamp(1.0 + RandomSigned(0.25 + (0.85 * strength)), 0.2, 3.0);
        using var lut = new Mat(1, 256, MatType.CV_8U);
        for (var i = 0; i < 256; i++)
        {
            var value = Math.Pow(i / 255.0, 1.0 / gamma) * 255.0;
            lut.Set(0, i, (byte)Math.Clamp((int)Math.Round(value), 0, 255));
        }

        var destination = new Mat();
        Cv2.LUT(source, lut, destination);
        return destination;
    }

    private static Mat HueShift(Mat source, double strength)
    {
        using var hsv = new Mat();
        Cv2.CvtColor(source, hsv, ColorConversionCodes.BGR2HSV);
        var shift = (int)Math.Round(RandomSigned(8.0 + (42.0 * strength)));

        var channels = hsv.Split();
        var hue = channels[0];
        for (var y = 0; y < hue.Rows; y++)
        {
            for (var x = 0; x < hue.Cols; x++)
            {
                var current = hue.At<byte>(y, x);
                var shifted = (current + shift) % 180;
                if (shifted < 0)
                {
                    shifted += 180;
                }

                hue.Set(y, x, (byte)shifted);
            }
        }

        Cv2.Merge(channels, hsv);
        var destination = new Mat();
        Cv2.CvtColor(hsv, destination, ColorConversionCodes.HSV2BGR);
        foreach (var channel in channels)
        {
            channel.Dispose();
        }

        return destination;
    }

    private static Mat Saturation(Mat source, double strength)
    {
        using var hsv = new Mat();
        Cv2.CvtColor(source, hsv, ColorConversionCodes.BGR2HSV);
        var factor = 1.0 + RandomSigned(0.2 + (0.8 * strength));

        var channels = hsv.Split();
        var saturation = channels[1];
        for (var y = 0; y < saturation.Rows; y++)
        {
            for (var x = 0; x < saturation.Cols; x++)
            {
                var current = saturation.At<byte>(y, x);
                var scaled = (int)Math.Round(current * factor);
                saturation.Set(y, x, (byte)Math.Clamp(scaled, 0, 255));
            }
        }

        Cv2.Merge(channels, hsv);
        var destination = new Mat();
        Cv2.CvtColor(hsv, destination, ColorConversionCodes.HSV2BGR);
        foreach (var channel in channels)
        {
            channel.Dispose();
        }

        return destination;
    }

    private static Mat Blur(Mat source, double strength)
    {
        var kernelSize = 3 + (int)Math.Round(strength * 8.0);
        if (kernelSize % 2 == 0)
        {
            kernelSize++;
        }

        kernelSize = Math.Clamp(kernelSize, 3, 15);
        var destination = new Mat();
        Cv2.GaussianBlur(source, destination, new Size(kernelSize, kernelSize), 0);
        return destination;
    }

    private static Mat Sharpen(Mat source, double strength)
    {
        var amount = 5.0 + (2.0 * strength);
        using var kernel = Mat.FromArray(new float[,]
        {
            { 0, -1, 0 },
            { -1, (float)amount, -1 },
            { 0, -1, 0 }
        });

        var destination = new Mat();
        Cv2.Filter2D(source, destination, -1, kernel);
        return destination;
    }

    private static Mat Noise(Mat source, double strength)
    {
        var sigma = 4.0 + (42.0 * strength);
        using var noise = new Mat(source.Size(), MatType.CV_16SC3);
        Cv2.Randn(noise, Scalar.All(0), Scalar.All(sigma));

        using var source16 = new Mat();
        source.ConvertTo(source16, MatType.CV_16SC3);
        using var noisy16 = new Mat();
        Cv2.Add(source16, noise, noisy16);

        var destination = new Mat();
        noisy16.ConvertTo(destination, MatType.CV_8UC3);
        return destination;
    }

    private static Mat Clahe(Mat source, double strength)
    {
        using var lab = new Mat();
        Cv2.CvtColor(source, lab, ColorConversionCodes.BGR2Lab);
        var channels = lab.Split();
        var clipLimit = 1.5 + (4.0 * strength);
        using var clahe = Cv2.CreateCLAHE(clipLimit, new Size(8, 8));
        clahe.Apply(channels[0], channels[0]);

        Cv2.Merge(channels, lab);
        var destination = new Mat();
        Cv2.CvtColor(lab, destination, ColorConversionCodes.Lab2BGR);
        foreach (var channel in channels)
        {
            channel.Dispose();
        }

        return destination;
    }

    private static Mat Cutout(Mat source, double strength)
    {
        var destination = source.Clone();
        var ratio = 0.08 + (0.32 * strength);
        var cutWidth = Math.Max(8, (int)Math.Round(source.Width * ratio));
        var cutHeight = Math.Max(8, (int)Math.Round(source.Height * ratio));

        var maxX = Math.Max(0, source.Width - cutWidth);
        var maxY = Math.Max(0, source.Height - cutHeight);
        var x = Random.Shared.Next(maxX + 1);
        var y = Random.Shared.Next(maxY + 1);

        Cv2.Rectangle(destination, new Rect(x, y, cutWidth, cutHeight), Scalar.All(0), -1);
        return destination;
    }

    private static Mat WarpAffine(Mat source, double m00, double m01, double m02, double m10, double m11, double m12)
    {
        using var matrix = new Mat(2, 3, MatType.CV_64F);
        matrix.Set(0, 0, m00);
        matrix.Set(0, 1, m01);
        matrix.Set(0, 2, m02);
        matrix.Set(1, 0, m10);
        matrix.Set(1, 1, m11);
        matrix.Set(1, 2, m12);
        var destination = new Mat();
        Cv2.WarpAffine(source, destination, matrix, source.Size(), InterpolationFlags.Linear, BorderTypes.Reflect101);
        return destination;
    }

    private static double RandomSigned(double maxAbs)
    {
        return (Random.Shared.NextDouble() * 2.0 - 1.0) * maxAbs;
    }

    private static string EnsureUniquePath(string path)
    {
        if (!File.Exists(path))
        {
            return path;
        }

        var directory = Path.GetDirectoryName(path) ?? string.Empty;
        var baseName = Path.GetFileNameWithoutExtension(path);
        var extension = Path.GetExtension(path);
        var sequence = 1;
        while (true)
        {
            var nextPath = Path.Combine(directory, $"{baseName}_{sequence:D2}{extension}");
            if (!File.Exists(nextPath))
            {
                return nextPath;
            }

            sequence++;
        }
    }

    private static string NormalizeName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return string.Empty;
        }

        return new string(name.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
    }
}
