using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Slideshow.Core;
using Slideshow.Indexer;

namespace Slideshow.Desktop;

public sealed class App : Application
{
    private PlaybackSession? _playback;
    public override void Initialize()
    {
        RequestedThemeVariant = ThemeVariant.Dark;
        Styles.Add(new FluentTheme());
    }
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            try
            {
                if (Program.StartupError is string startupError) throw new ArgumentException(startupError);
                var services = new AppServices(Program.Options.DataDirectory ?? SettingsStore.DefaultDirectory);
                var settings = services.Store.Load();
                if (Program.Options.Mode == LaunchMode.Configure)
                {
                    var window = new SettingsWindow(services, settings);
                    desktop.MainWindow = window;
                    window.Closed += (_, _) => desktop.Shutdown();
                    window.Show();
                    if (OperatingSystem.IsWindows() && Program.Options.ParentWindow != 0 && window.TryGetPlatformHandle() is { } handle)
                        Slideshow.Windows.NativePreview.SetOwner(handle.Handle, Program.Options.ParentWindow);
                }
                else
                {
                    _playback = new PlaybackSession(services, settings, Program.Options, () => desktop.Shutdown());
                    _playback.Start();
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or ArgumentException or Microsoft.Data.Sqlite.SqliteException)
            {
                var error = new Window { Title = "MozzCat Slideshow — unable to start", Width = 620, Height = 320, Content = new TextBlock { Text = ex.Message + "\n\nYour saved settings have not been overwritten. Correct the file or choose a separate --data-dir to start with a new profile.", TextWrapping = Avalonia.Media.TextWrapping.Wrap, Margin = new Thickness(28) } };
                desktop.MainWindow = error;
                error.Closed += (_, _) => desktop.Shutdown(1);
                error.Show();
            }
        }
        base.OnFrameworkInitializationCompleted();
    }
}

public sealed class AppServices
{
    public SettingsStore Store { get; }
    public Catalog Catalog { get; }
    private readonly SemaphoreSlim _scanGate = new(1, 1);
    public AppServices(string directory)
    {
        Store = new(directory);
        Catalog = new(directory);
        Catalog.Initialize();
    }
    public async Task<ScanResult> ScanAsync(AppSettings settings, IProgress<ScanProgress>? progress, CancellationToken token)
    {
        await _scanGate.WaitAsync(token);
        try { return await new PhotoScanner(Catalog).ScanAsync(settings, progress, token); }
        finally { _scanGate.Release(); }
    }
    public void Log(string text)
    {
        try
        {
            var file = Path.Combine(Store.DirectoryPath, "diagnostics.log");
            if (File.Exists(file) && new FileInfo(file).Length > 1_000_000) File.Move(file, file + ".previous", true);
            File.AppendAllText(file, $"{DateTimeOffset.Now:O} {text}{Environment.NewLine}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Console.Error.WriteLine("Unable to write diagnostics: " + ex.Message); }
    }
}
