using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PhotoNormaliser.Models;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using SixLabors.ImageSharp.Processing.Processors.Quantization;

namespace PhotoNormaliser.Services;

public sealed record ProcessOutcome(long OutputSizeBytes, string? Note);

/// <summary>
/// Decodes photos (via ImageSharp, falling back to the Windows imaging codecs for formats
/// ImageSharp can't read, e.g. HEIC) and re-encodes them to a target format and byte-size budget.
/// </summary>
public static class ImageProcessingService
{
    private static readonly string[] SupportedExtensionsArray =
    {
        ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".tif", ".tiff", ".webp", ".heic", ".heif"
    };

    private static readonly int[] PngColorSteps = { 0, 256, 128, 64, 32, 16 };

    public static IReadOnlyList<string> SupportedExtensions => SupportedExtensionsArray;

    public static bool IsSupported(string path)
    {
        string ext = Path.GetExtension(path);
        foreach (var supported in SupportedExtensionsArray)
        {
            if (string.Equals(supported, ext, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    public static async Task<ProcessOutcome> ProcessAsync(
        string sourcePath,
        string destinationPath,
        OutputFormat format,
        long targetBytes,
        bool allowDownscale,
        CancellationToken ct)
    {
        using Image<Rgba32> image = await LoadAsRgba32Async(sourcePath, ct).ConfigureAwait(false);

        image.Mutate(x => x.AutoOrient());

        byte[] encoded;
        string? note;

        if (format == OutputFormat.Jpeg)
        {
            image.Mutate(x => x.BackgroundColor(SixLabors.ImageSharp.Color.White));
            (encoded, note) = EncodeJpegToTarget(image, targetBytes, allowDownscale, ct);
        }
        else
        {
            (encoded, note) = EncodePngToTarget(image, targetBytes, allowDownscale, ct);
        }

        string? destDir = Path.GetDirectoryName(destinationPath);
        if (!string.IsNullOrEmpty(destDir))
        {
            Directory.CreateDirectory(destDir);
        }

        await File.WriteAllBytesAsync(destinationPath, encoded, ct).ConfigureAwait(false);

        return new ProcessOutcome(encoded.LongLength, note);
    }

    private static async Task<Image<Rgba32>> LoadAsRgba32Async(string path, CancellationToken ct)
    {
        string ext = Path.GetExtension(path).ToLowerInvariant();

        if (ext is ".heic" or ".heif")
        {
            return LoadViaWindowsCodec(path);
        }

        try
        {
            using Image loaded = await Image.LoadAsync(path, ct).ConfigureAwait(false);
            return loaded.CloneAs<Rgba32>();
        }
        catch (UnknownImageFormatException)
        {
            return LoadViaWindowsCodec(path);
        }
        catch (InvalidImageContentException)
        {
            return LoadViaWindowsCodec(path);
        }
    }

    /// <summary>
    /// Falls back to the OS's WIC image codecs (used for HEIC/HEIF, and as a safety net for any
    /// other format the OS understands but ImageSharp doesn't). Runs on a dedicated STA thread
    /// because WIC's BitmapDecoder requires one.
    /// </summary>
    private static Image<Rgba32> LoadViaWindowsCodec(string path)
    {
        return RunOnSta(() =>
        {
            try
            {
                var uri = new Uri(Path.GetFullPath(path));
                BitmapDecoder decoder = BitmapDecoder.Create(uri, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                BitmapFrame frame = decoder.Frames[0];

                var converted = new FormatConvertedBitmap();
                converted.BeginInit();
                converted.Source = frame;
                converted.DestinationFormat = PixelFormats.Bgra32;
                converted.EndInit();

                int width = converted.PixelWidth;
                int height = converted.PixelHeight;
                int stride = width * 4;
                byte[] pixels = new byte[height * stride];
                converted.CopyPixels(pixels, stride, 0);

                using Image<Bgra32> bgra = Image.LoadPixelData<Bgra32>(pixels, width, height);
                return bgra.CloneAs<Rgba32>();
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException(
                    "Couldn't decode this image. If it's a HEIC/HEIF photo, install the free " +
                    "'HEIF Image Extensions' from the Microsoft Store, then try again.", ex);
            }
        });
    }

    private static T RunOnSta<T>(Func<T> func)
    {
        T result = default!;
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                result = func();
            }
            catch (Exception ex)
            {
                error = ex;
            }
        })
        {
            IsBackground = true
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (error != null)
        {
            throw error;
        }

        return result;
    }

    private static (byte[] Data, string? Note) EncodeJpegToTarget(
        Image<Rgba32> source, long targetBytes, bool allowDownscale, CancellationToken ct)
    {
        byte[] atMaxQuality = EncodeJpeg(source, 95);
        if (atMaxQuality.LongLength <= targetBytes)
        {
            return (atMaxQuality, null);
        }

        byte[]? fit = BinarySearchJpegQuality(source, targetBytes, ct);
        if (fit != null)
        {
            return (fit, null);
        }

        if (!allowDownscale)
        {
            return (EncodeJpeg(source, 1), "Couldn't reach the target size without resizing; saved at lowest quality.");
        }

        Image<Rgba32> current = source.Clone();
        try
        {
            for (int attempt = 0; attempt < 12; attempt++)
            {
                ct.ThrowIfCancellationRequested();

                byte[] lowQuality = EncodeJpeg(current, 1);
                if (lowQuality.LongLength <= targetBytes)
                {
                    byte[]? better = BinarySearchJpegQuality(current, targetBytes, ct);
                    byte[] result = better ?? lowQuality;
                    string? note = current.Width != source.Width || current.Height != source.Height
                        ? $"Resized to {current.Width}×{current.Height} to fit the target size."
                        : null;
                    return (result, note);
                }

                double ratio = Math.Clamp(Math.Sqrt((double)targetBytes / lowQuality.LongLength) * 0.92, 0.35, 0.95);
                int newWidth = Math.Max(48, (int)(current.Width * ratio));
                int newHeight = Math.Max(48, (int)(current.Height * ratio));

                Image<Rgba32> resized = current.Clone(x => x.Resize(newWidth, newHeight));
                current.Dispose();
                current = resized;
            }

            byte[] finalBytes = EncodeJpeg(current, 1);
            bool fitsNow = finalBytes.LongLength <= targetBytes;
            string finalNote = $"Resized to {current.Width}×{current.Height}; " +
                                (fitsNow ? "fit the target size." : "still above target after maximum downscaling.");
            return (finalBytes, finalNote);
        }
        finally
        {
            current.Dispose();
        }
    }

    private static byte[]? BinarySearchJpegQuality(Image<Rgba32> image, long targetBytes, CancellationToken ct)
    {
        int min = 1, max = 95;
        byte[]? bestFit = null;

        while (min <= max)
        {
            ct.ThrowIfCancellationRequested();
            int mid = (min + max) / 2;
            byte[] candidate = EncodeJpeg(image, mid);
            if (candidate.LongLength <= targetBytes)
            {
                bestFit = candidate;
                min = mid + 1;
            }
            else
            {
                max = mid - 1;
            }
        }

        return bestFit;
    }

    private static byte[] EncodeJpeg(Image<Rgba32> image, int quality)
    {
        using var ms = new MemoryStream();
        image.Save(ms, new JpegEncoder { Quality = quality });
        return ms.ToArray();
    }

    private static (byte[] Data, string? Note) EncodePngToTarget(
        Image<Rgba32> source, long targetBytes, bool allowDownscale, CancellationToken ct)
    {
        Image<Rgba32> current = source.Clone();
        try
        {
            for (int attempt = 0; attempt < 12; attempt++)
            {
                foreach (int colors in PngColorSteps)
                {
                    ct.ThrowIfCancellationRequested();
                    byte[] candidate = EncodePng(current, colors);
                    if (candidate.LongLength <= targetBytes)
                    {
                        return (candidate, BuildPngNote(source, current, colors));
                    }
                }

                if (!allowDownscale)
                {
                    byte[] smallest = EncodePng(current, PngColorSteps[^1]);
                    return (smallest, "Target size too small for PNG without resizing; saved smallest achievable.");
                }

                int newWidth = Math.Max(48, (int)(current.Width * 0.85));
                int newHeight = Math.Max(48, (int)(current.Height * 0.85));
                Image<Rgba32> resized = current.Clone(x => x.Resize(newWidth, newHeight));
                current.Dispose();
                current = resized;
            }

            byte[] finalBytes = EncodePng(current, PngColorSteps[^1]);
            bool fitsNow = finalBytes.LongLength <= targetBytes;
            string note = $"Resized to {current.Width}×{current.Height}; " +
                           (fitsNow ? "fit the target size." : "still above target after maximum downscaling.");
            return (finalBytes, note);
        }
        finally
        {
            current.Dispose();
        }
    }

    private static string? BuildPngNote(Image<Rgba32> source, Image<Rgba32> current, int colors)
    {
        bool resized = current.Width != source.Width || current.Height != source.Height;
        if (!resized && colors == 0)
        {
            return null;
        }

        var parts = new List<string>();
        if (colors > 0)
        {
            parts.Add($"reduced to {colors} colors");
        }

        if (resized)
        {
            parts.Add($"resized to {current.Width}×{current.Height}");
        }

        return "Image " + string.Join(" and ", parts) + " to fit the target size.";
    }

    private static byte[] EncodePng(Image<Rgba32> image, int colors)
    {
        using var ms = new MemoryStream();
        var encoder = new PngEncoder
        {
            CompressionLevel = PngCompressionLevel.BestCompression,
            ColorType = colors > 0 ? PngColorType.Palette : PngColorType.RgbWithAlpha,
            Quantizer = colors > 0 ? new WuQuantizer(new QuantizerOptions { MaxColors = colors }) : null
        };

        image.Save(ms, encoder);
        return ms.ToArray();
    }
}
