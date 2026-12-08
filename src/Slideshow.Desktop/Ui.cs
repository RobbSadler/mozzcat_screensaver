using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Controls.Templates;
using Slideshow.Core;

namespace Slideshow.Desktop;

internal static class Ui
{
    public static readonly IBrush Muted = Brush.Parse("#A6B7C9");
    public static TextBlock Text(string text, double size = 14, IBrush? brush = null) => new() { Text = text, FontSize = size, Foreground = brush ?? Brushes.White, TextWrapping = TextWrapping.Wrap };
    public static StackPanel Stack(params Control[] children)
    {
        var panel = new StackPanel { Spacing = 12 };
        foreach (var child in children) panel.Children.Add(child);
        return panel;
    }
    public static Control Field(string label, Control control) => Stack(Text(label, 13, Muted), control);
    public static ComboBox Choice<T>(T selected) where T : struct, Enum => new() { ItemsSource = Enum.GetValues<T>(), ItemTemplate = new FuncDataTemplate<object>((value, _) => new TextBlock { Text = ChoiceLabel(value) }), SelectedItem = selected, HorizontalAlignment = HorizontalAlignment.Stretch };
    private static string ChoiceLabel(object? value) => value switch
    {
        Slideshow.Core.SelectionMode.All => "All photos",
        Slideshow.Core.SelectionMode.CurrentMonth => "This month, all years",
        Slideshow.Core.SelectionMode.SpecifiedMonth => "Chosen month, all years",
        Slideshow.Core.SelectionMode.YearMonth => "Chosen year and month",
        Slideshow.Core.SelectionMode.OnThisDay => "On this day, all years",
        DatePriority.ExifThenFolder => "EXIF, then folder date",
        DatePriority.FolderThenExif => "Folder date, then EXIF",
        DatePriority.FolderOnly => "Folder date only",
        FolderDateMode.YearMonthHierarchy => "Year / month folders",
        FolderDateMode.DatedFolder => "Dated folder (YYYY-MM-DD)",
        FolderDateMode.IgnoreFolders => "Ignore folder dates",
        MonitorMode.SameImage => "Same image on every display",
        MonitorMode.DifferentImages => "Different images per display",
        _ => System.Text.RegularExpressions.Regex.Replace(value?.ToString() ?? "", "(?<=[a-z])(?=[A-Z])", " ")
    };
    public static T Selected<T>(ComboBox control) where T : struct, Enum => control.SelectedItem is T item ? item : default;
    public static NumericUpDown Number(double value, double min, double max, double step = 1) => new() { Value = (decimal)value, Minimum = (decimal)min, Maximum = (decimal)max, Increment = (decimal)step, HorizontalAlignment = HorizontalAlignment.Stretch };
    public static double Value(NumericUpDown control) => (double)(control.Value ?? control.Minimum);
    public static Button Button(string text, Action action)
    {
        var button = new Button { Content = text, Padding = new Thickness(18, 10) };
        button.Click += (_, _) => action();
        return button;
    }
    public static Border Card(Control content) => new() { Background = Brush.Parse("#172332"), CornerRadius = new CornerRadius(12), Padding = new Thickness(20), Child = content };
    public static Grid Columns(params Control[] controls)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions(string.Join(",", controls.Select(_ => "*"))), ColumnSpacing = 18 };
        for (int i = 0; i < controls.Length; i++) { Grid.SetColumn(controls[i], i); grid.Children.Add(controls[i]); }
        return grid;
    }
}
