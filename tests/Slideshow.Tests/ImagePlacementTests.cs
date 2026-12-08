using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Slideshow.Core;
using Slideshow.Desktop;
using Xunit;

namespace Slideshow.Tests;

public class ImagePlacementTests
{
    [AvaloniaTheory]
    [InlineData(ImageFit.Fit, 800, 600)]
    [InlineData(ImageFit.Fit, 600, 800)]
    [InlineData(ImageFit.Fill, 800, 600)]
    [InlineData(ImageFit.Fill, 600, 800)]
    [InlineData(ImageFit.Stretch, 800, 600)]
    [InlineData(ImageFit.Stretch, 600, 800)]
    public void ReusedSurfaceCentersEveryPhotoAcrossAspectAndOrientationChanges(ImageFit fit, int width, int height)
    {
        var surface = new PhotoSurface();
        var window = new Window { Width = width, Height = height, Content = surface };
        var settings = new AppSettings { Fit = fit, Overlay = new() { ShowDate = false, ShowLocation = false } };
        var bitmaps = new List<Bitmap>();
        window.Show();
        try
        {
            (int Width, int Height, int Orientation)[] frames =
            [
                (120, 80, 1), (80, 120, 1), (120, 80, 6), (80, 120, 8),
                (120, 80, 1), (80, 120, 3), (120, 80, 2), (80, 120, 4),
                (120, 80, 5), (80, 120, 7), (120, 80, 8), (80, 120, 6)
            ];
            int frameNumber = 0;
            foreach (var frame in frames)
            {
                if (frameNumber++ == 6)
                {
                    surface.Clear("Loading the next photo…");
                    window.Width = height;
                    window.Height = width;
                    window.UpdateLayout();
                }
                using var raw = new SkiaSharp.SKBitmap(frame.Width, frame.Height);
                raw.Erase(SkiaSharp.SKColors.Red);
                using var encoded = raw.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
                using var input = new MemoryStream(encoded.ToArray());
                var bitmap = new Bitmap(input);
                bitmaps.Add(bitmap);
                surface.Present(new("fixture.png", PhotoDate.Unknown, Orientation: frame.Orientation), bitmap, settings);
                window.UpdateLayout();
                using var screenshot = window.CaptureRenderedFrame();
                Assert.NotNull(screenshot);
                using var png = new MemoryStream(); screenshot.Save(png, new PngBitmapEncoderOptions()); png.Position = 0;
                using var pixels = SkiaSharp.SKBitmap.Decode(png);
                double orientedWidth = frame.Orientation >= 5 ? frame.Height : frame.Width;
                double orientedHeight = frame.Orientation >= 5 ? frame.Width : frame.Height;
                double scale = Math.Min(pixels.Width / orientedWidth, pixels.Height / orientedHeight);
                double imageWidth = fit == ImageFit.Fit ? orientedWidth * scale : pixels.Width;
                double imageHeight = fit == ImageFit.Fit ? orientedHeight * scale : pixels.Height;
                double left = (pixels.Width - imageWidth) / 2, top = (pixels.Height - imageHeight) / 2;
                try
                {
                    foreach (double x in new[] { .1, .5, .9 })
                        foreach (double y in new[] { .1, .5, .9 })
                        {
                            int px = (int)(left + imageWidth * x), py = (int)(top + imageHeight * y);
                            var color = pixels.GetPixel(px, py);
                            Assert.True(color.Red > 200 && color.Blue < 30 && color.Green < 30,
                                $"{fit} {pixels.Width}x{pixels.Height}, image {frame.Width}x{frame.Height}, EXIF {frame.Orientation}: expected photo at {px},{py}, got {color}.");
                        }
                    if (left > 5) Assert.True(pixels.GetPixel(1, pixels.Height / 2).Red < 30, "Fit must preserve side letterboxing.");
                    if (top > 5) Assert.True(pixels.GetPixel(pixels.Width / 2, 1).Red < 30, "Fit must preserve top letterboxing.");
                    var output = Environment.GetEnvironmentVariable("MOZZCAT_SCREENSHOTS");
                    if (output is not null && fit == ImageFit.Fit && width == 800 && frame == (120, 80, 6))
                    {
                        Directory.CreateDirectory(output);
                        screenshot.Save(Path.Combine(output, "placement-fixed-Fit-800x600-exif6.png"), new PngBitmapEncoderOptions());
                    }
                }
                catch
                {
                    var output = Environment.GetEnvironmentVariable("MOZZCAT_SCREENSHOTS");
                    if (output is not null)
                    {
                        Directory.CreateDirectory(output);
                        screenshot.Save(Path.Combine(output, $"placement-{fit}-{width}x{height}-exif{frame.Orientation}.png"), new PngBitmapEncoderOptions());
                    }
                    throw;
                }
            }
        }
        finally { window.Close(); foreach (var bitmap in bitmaps) bitmap.Dispose(); }
    }
}
