namespace Slideshow.Core;

public enum LaunchMode { Configure, Slideshow, ScreenSaver, EmbeddedPreview }
public sealed record LaunchOptions(LaunchMode Mode, bool Windowed, string? DataDirectory, nint ParentWindow = 0)
{
    public static LaunchOptions Parse(string[] args)
    {
        LaunchMode? mode = null;
        bool windowed = false;
        string? data = null;
        nint parent = 0;
        void SetMode(LaunchMode value)
        {
            if (mode.HasValue) throw new ArgumentException("Choose only one launch mode.");
            mode = value;
        }
        for (int i = 0; i < args.Length; i++)
        {
            var arg = args[i].ToLowerInvariant();
            switch (arg)
            {
                case "--configure": SetMode(LaunchMode.Configure); break;
                case "--slideshow": SetMode(LaunchMode.Slideshow); break;
                case "--windowed": windowed = true; break;
                case "--data-dir":
                    if (++i >= args.Length || string.IsNullOrWhiteSpace(args[i])) throw new ArgumentException("--data-dir requires a directory path.");
                    data = Path.GetFullPath(args[i]); break;
                case "/s": case "-s": SetMode(LaunchMode.ScreenSaver); break;
                case "/c": case "-c":
                    SetMode(LaunchMode.Configure);
                    if (i + 1 < args.Length && long.TryParse(args[i + 1], out var owner)) { parent = checked((nint)owner); i++; }
                    break;
                case "/p": case "-p":
                    SetMode(LaunchMode.EmbeddedPreview);
                    if (++i >= args.Length || !long.TryParse(args[i], out var handle) || handle <= 0) throw new ArgumentException("/p requires a valid parent window handle.");
                    parent = checked((nint)handle); break;
                default:
                    if (arg.StartsWith("/p:") || arg.StartsWith("-p:"))
                    {
                        SetMode(LaunchMode.EmbeddedPreview);
                        if (!long.TryParse(arg[3..], out var h) || h <= 0) throw new ArgumentException("Invalid preview window handle.");
                        parent = checked((nint)h);
                    }
                    else if (arg.StartsWith("/c:") || arg.StartsWith("-c:"))
                    {
                        SetMode(LaunchMode.Configure);
                        if (!long.TryParse(arg[3..], out var h) || h < 0) throw new ArgumentException("Invalid configuration window handle.");
                        parent = checked((nint)h);
                    }
                    else throw new ArgumentException($"Unknown argument: {args[i]}");
                    break;
            }
        }
        if (windowed && mode is LaunchMode.ScreenSaver or LaunchMode.EmbeddedPreview) throw new ArgumentException("--windowed is available only for manual playback.");
        if (windowed && mode is null) mode = LaunchMode.Slideshow;
        return new(mode ?? LaunchMode.Configure, windowed, data, parent);
    }
}
