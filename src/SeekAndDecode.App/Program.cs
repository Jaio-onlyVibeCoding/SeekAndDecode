using Avalonia;
using SeekAndDecode.App.Services;
using SeekAndDecode.Infrastructure;
using SeekAndDecode.Infrastructure.IO;
using SeekAndDecode.Infrastructure.Logging;
using SeekAndDecode.Infrastructure.Minigame;

namespace SeekAndDecode.App;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // The minigame process (spec/90, decision M6-8): no window, no log, no settings; it only talks to the app that started it
        if (args.Contains(MinigameChild.Argument, StringComparer.OrdinalIgnoreCase))
        {
            using var renderer = new SeekAndDecode.App.Minigame.SkiaSceneRenderer();
            return MinigameChild.Run(args, renderer);
        }

        if (args.Contains("--selftest", StringComparer.OrdinalIgnoreCase))
        {
            return SelfTest.Run(Console.Out);
        }

        try
        {
            return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
#pragma warning disable CA1031 // Last line of defence: log whatever escaped before the process ends (spec/70)
        catch (Exception ex)
#pragma warning restore CA1031
        {
            using var log = new FileAppLog(AppDataLocation.Default.LogsFolder, new SystemClock());
            log.Error($"Seek and Decode {AppInfo.Version} stopped because of an unexpected error.", ex);
            return 1;
        }
    }

    // Also used by the visual designer.
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
}
