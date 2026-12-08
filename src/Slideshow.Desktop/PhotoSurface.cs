using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Slideshow.Core;

namespace Slideshow.Desktop;

public sealed class PhotoSurface : Grid
{
    private readonly Image _image = new();
    private readonly LayoutTransformControl _imageHost;
    private readonly Viewbox _imageFit;
    private readonly TextBlock _date = Ui.Text(""), _location = Ui.Text(""), _filename = Ui.Text("");
    private readonly TextBlock _status = Ui.Text("", 20, Ui.Muted);
    private readonly Border _overlay;
    private OverlaySettings _settings = new();
    public PhotoSurface()
    {
        Background = Brush.Parse("#071018"); ClipToBounds = true;
        _overlay = new Border { Child = Ui.Stack(_date, _location, _filename), CornerRadius = new CornerRadius(8), Padding = new Thickness(16), IsHitTestVisible = false };
        _status.HorizontalAlignment = HorizontalAlignment.Center; _status.VerticalAlignment = VerticalAlignment.Center; _status.Margin = new Thickness(36); _status.MaxWidth = 600;
        _imageHost = new LayoutTransformControl { Child = _image };
        _imageFit = new Viewbox { Child = _imageHost };
        Children.Add(_imageFit); Children.Add(_status); Children.Add(_overlay);
        SizeChanged += (_, _) => ConstrainOverlay();
    }
    public bool HasImage => _image.Source is not null;
    public void Present(Photo photo, Bitmap bitmap, AppSettings settings)
    {
        _image.Source = bitmap;
        // Rotate at the bitmap's natural size first. The outer Viewbox then fits
        // the oriented rectangle to the display, keeping letterboxing out of the rotation.
        _image.Width = bitmap.Size.Width;
        _image.Height = bitmap.Size.Height;
        _image.Stretch = Stretch.Fill;
        _imageHost.LayoutTransform = new MatrixTransform(photo.Orientation switch
        {
            2 => new Matrix(-1, 0, 0, 1, 0, 0), 3 => new Matrix(-1, 0, 0, -1, 0, 0),
            4 => new Matrix(1, 0, 0, -1, 0, 0), 5 => new Matrix(0, 1, 1, 0, 0, 0),
            6 => new Matrix(0, 1, -1, 0, 0, 0), 7 => new Matrix(0, -1, -1, 0, 0, 0),
            8 => new Matrix(0, -1, 1, 0, 0, 0), _ => Matrix.Identity
        });
        _imageFit.Stretch = settings.Fit switch { ImageFit.Fill => Stretch.UniformToFill, ImageFit.Stretch => Stretch.Fill, _ => Stretch.Uniform };
        _status.Text = "";
        ApplyText(photo, settings.Overlay);
    }
    public void Clear(string message)
    {
        _image.Source = null; _overlay.IsVisible = false; _status.Text = message;
    }
    public void ShowSample(OverlaySettings settings)
    {
        _status.Text = "Overlay preview";
        ApplyText(new("Sample photograph.jpg", new(2020, 11, null, "folder"), "Lake District, England"), settings);
    }
    private void ApplyText(Photo photo, OverlaySettings settings)
    {
        _settings = settings;
        _date.Text = photo.Date.Format(); _date.IsVisible = settings.ShowDate && !string.IsNullOrEmpty(_date.Text);
        _location.Text = photo.Location; _location.IsVisible = settings.ShowLocation && !string.IsNullOrEmpty(photo.Location);
        _filename.Text = Path.GetFileName(photo.Path); _filename.IsVisible = settings.ShowFilename;
        _date.FontSize = settings.FontSize; _location.FontSize = settings.FontSize * .8; _filename.FontSize = settings.FontSize * .65;
        _overlay.IsVisible = _date.IsVisible || _location.IsVisible || _filename.IsVisible;
        _overlay.Background = new SolidColorBrush(Color.FromArgb((byte)(settings.BackgroundOpacity * 255), 0, 0, 0));
        int anchor = (int)settings.Anchor;
        _overlay.HorizontalAlignment = (anchor % 3) switch { 1 => HorizontalAlignment.Center, 2 => HorizontalAlignment.Right, _ => HorizontalAlignment.Left };
        _overlay.VerticalAlignment = (anchor / 3) switch { 1 => VerticalAlignment.Center, 2 => VerticalAlignment.Bottom, _ => VerticalAlignment.Top };
        foreach (var text in new[] { _date, _location, _filename }) text.TextAlignment = (anchor % 3) switch { 1 => TextAlignment.Center, 2 => TextAlignment.Right, _ => TextAlignment.Left };
        ConstrainOverlay();
    }
    private void ConstrainOverlay()
    {
        double margin = Math.Min(_settings.Margin, Math.Max(0, Math.Min(Bounds.Width, Bounds.Height) / 8));
        _overlay.Margin = new Thickness(margin);
        _overlay.MaxWidth = Math.Max(1, Math.Min(900, Bounds.Width - margin * 2));
        _overlay.MaxHeight = Math.Max(1, Bounds.Height - margin * 2);
    }
}
