using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MonitorFusion.Core.Models;
using MonitorFusion.Core.Services;

namespace MonitorFusion.App.Services;

/// <summary>
/// Wallpaper adjustments on top of the Windows Imaging Component (through WPF's imaging API),
/// so no third-party imaging library or licence key is needed.
///
/// The colour operations use the same formulas as the ImageSharp processors they replace,
/// applied in the same order: brightness, contrast, grayscale (BT.709), sepia, invert, blur,
/// rotate, flip. Gaussian blur is approximated with three box-blur passes, which keeps it
/// fast (independent of the radius) on 7680×2160 images.
/// </summary>
public sealed class WicImageProcessor : IImageProcessor
{
    public void Process(string sourcePath, ImageAdjustments adjustments, string outputPath)
    {
        BitmapSource source;
        using (var stream = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            source = new FormatConvertedBitmap(decoder.Frames[0], PixelFormats.Bgra32, null, 0);
        }

        int width = source.PixelWidth, height = source.PixelHeight, stride = width * 4;
        var pixels = new byte[stride * height];
        source.CopyPixels(pixels, stride, 0);

        ApplyColourAdjustments(pixels, adjustments);
        if (adjustments.Blur > 0)
            BoxBlur.GaussianApproximation(pixels, width, height, adjustments.Blur);

        BitmapSource result = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, stride);
        result = ApplyGeometry(result, adjustments);

        Save(result, outputPath);
    }

    // ── Colour ────────────────────────────────────────────────────────────────

    internal static void ApplyColourAdjustments(byte[] bgra, ImageAdjustments a)
    {
        bool any = a.Brightness != 0 || a.Contrast != 0 || a.Grayscale || a.Sepia || a.Invert;
        if (!any) return;

        float brightness = 1f + a.Brightness;   // ImageSharp Brightness(1 + b): multiply
        float contrast   = 1f + a.Contrast;     // ImageSharp Contrast(1 + c): scale around mid-grey

        Parallel.For(0, bgra.Length / 4, i =>
        {
            int p = i * 4;
            float b = bgra[p] / 255f, g = bgra[p + 1] / 255f, r = bgra[p + 2] / 255f;

            if (a.Brightness != 0)
            {
                r = Clamp(r * brightness); g = Clamp(g * brightness); b = Clamp(b * brightness);
            }
            if (a.Contrast != 0)
            {
                r = Clamp((r - 0.5f) * contrast + 0.5f);
                g = Clamp((g - 0.5f) * contrast + 0.5f);
                b = Clamp((b - 0.5f) * contrast + 0.5f);
            }
            if (a.Grayscale)
            {
                float y = 0.2126f * r + 0.7152f * g + 0.0722f * b;
                r = g = b = Clamp(y);
            }
            if (a.Sepia)
            {
                float sr = 0.393f * r + 0.769f * g + 0.189f * b;
                float sg = 0.349f * r + 0.686f * g + 0.168f * b;
                float sb = 0.272f * r + 0.534f * g + 0.131f * b;
                r = Clamp(sr); g = Clamp(sg); b = Clamp(sb);
            }
            if (a.Invert)
            {
                r = 1f - r; g = 1f - g; b = 1f - b;
            }

            bgra[p]     = ToByte(b);
            bgra[p + 1] = ToByte(g);
            bgra[p + 2] = ToByte(r);
        });
    }

    private static float Clamp(float v) => v < 0f ? 0f : v > 1f ? 1f : v;
    private static byte ToByte(float v) => (byte)(v * 255f + 0.5f);

    // ── Geometry ──────────────────────────────────────────────────────────────

    private static BitmapSource ApplyGeometry(BitmapSource image, ImageAdjustments a)
    {
        // The model allows 0/90/180/270; anything else is rounded to the nearest quarter turn
        // (WIC transforms only support orthogonal rotations).
        int rotation = (int)(Math.Round((((a.Rotation % 360) + 360) % 360) / 90.0) * 90) % 360;
        if (rotation == 0 && !a.FlipHorizontal && !a.FlipVertical) return image;

        var group = new TransformGroup();
        if (rotation != 0) group.Children.Add(new RotateTransform(rotation));
        if (a.FlipHorizontal || a.FlipVertical)
            group.Children.Add(new ScaleTransform(a.FlipHorizontal ? -1 : 1, a.FlipVertical ? -1 : 1));

        return new TransformedBitmap(image, group);
    }

    // ── Output ────────────────────────────────────────────────────────────────

    private static void Save(BitmapSource image, string outputPath)
    {
        BitmapEncoder encoder = Path.GetExtension(outputPath).Equals(".png", StringComparison.OrdinalIgnoreCase)
            ? new PngBitmapEncoder()
            : new JpegBitmapEncoder { QualityLevel = 95 };
        encoder.Frames.Add(BitmapFrame.Create(image));

        // Write to a temp file first so a half-written image is never picked up as cached.
        string tempPath = outputPath + ".tmp";
        using (var file = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
            encoder.Save(file);
        File.Move(tempPath, outputPath, overwrite: true);
    }
}

/// <summary>
/// Gaussian blur approximated by three successive box blurs (W. Jarosz, "Fast Image
/// Convolutions"). Cost per pixel does not depend on sigma. Edges repeat the border pixel.
/// </summary>
internal static class BoxBlur
{
    public static void GaussianApproximation(byte[] bgra, int width, int height, float sigma)
    {
        var temp = new byte[bgra.Length];
        foreach (int size in BoxSizesForGauss(sigma, 3))
        {
            int radius = (size - 1) / 2;
            if (radius <= 0) continue;
            Horizontal(bgra, temp, width, height, radius);
            Vertical(temp, bgra, width, height, radius);
        }
    }

    /// <summary>Box widths whose three successive passes approximate a Gaussian of <paramref name="sigma"/>.</summary>
    internal static int[] BoxSizesForGauss(float sigma, int n)
    {
        double wIdeal = Math.Sqrt(12.0 * sigma * sigma / n + 1);
        int wl = (int)Math.Floor(wIdeal);
        if (wl % 2 == 0) wl--;
        int wu = wl + 2;
        double mIdeal = (12.0 * sigma * sigma - n * wl * wl - 4.0 * n * wl - 3.0 * n) / (-4.0 * wl - 4);
        int m = (int)Math.Round(mIdeal);
        var sizes = new int[n];
        for (int i = 0; i < n; i++) sizes[i] = i < m ? wl : wu;
        return sizes;
    }

    private static void Horizontal(byte[] src, byte[] dst, int width, int height, int r)
    {
        int stride = width * 4;
        float inv = 1f / (2 * r + 1);
        Parallel.For(0, height, y =>
        {
            int row = y * stride;
            for (int c = 0; c < 4; c++)
            {
                int first = src[row + c], last = src[row + (width - 1) * 4 + c];
                // Window for x = 0 minus its rightmost element: r copies of the edge
                // (positions -r..-1) plus positions 0..r-1.
                int sum = first * r;
                for (int x = 0; x < r; x++)
                    sum += src[row + Math.Min(x, width - 1) * 4 + c];

                for (int x = 0; x < width; x++)
                {
                    int addX = x + r;
                    sum += addX < width ? src[row + addX * 4 + c] : last;
                    dst[row + x * 4 + c] = (byte)(sum * inv + 0.5f);
                    int subX = x - r;
                    sum -= subX >= 0 ? src[row + subX * 4 + c] : first;
                }
            }
        });
    }

    private static void Vertical(byte[] src, byte[] dst, int width, int height, int r)
    {
        int stride = width * 4;
        float inv = 1f / (2 * r + 1);
        const int band = 256; // bytes per work item; keeps rows cache-friendly
        int bands = (stride + band - 1) / band;
        Parallel.For(0, bands, bi =>
        {
            int start = bi * band, end = Math.Min(stride, start + band);
            var sum = new int[end - start];
            int lastRow = (height - 1) * stride;

            for (int i = start; i < end; i++)
            {
                int s = src[i] * r; // rows -r..-1 repeat the first row
                for (int y = 0; y < r; y++)
                    s += src[Math.Min(y, height - 1) * stride + i];
                sum[i - start] = s;
            }

            for (int y = 0; y < height; y++)
            {
                int addRow = y + r < height ? (y + r) * stride : lastRow;
                int subRow = y - r >= 0 ? (y - r) * stride : 0;
                int row = y * stride;
                for (int i = start; i < end; i++)
                {
                    int s = sum[i - start] + src[addRow + i];
                    dst[row + i] = (byte)(s * inv + 0.5f);
                    sum[i - start] = s - src[subRow + i];
                }
            }
        });
    }
}
