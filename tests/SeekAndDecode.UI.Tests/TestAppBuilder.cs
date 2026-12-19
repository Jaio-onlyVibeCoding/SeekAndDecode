using Avalonia;
using Avalonia.Headless;
using SeekAndDecode.UI.Tests;

[assembly: AvaloniaTestApplication(typeof(TestAppBuilder))]

// One headless application for the whole run: re-creating it for every test let a background thread occasionally become the owner
// of the new UI dispatcher ("The calling thread cannot access this object", ~1 run in 4 with the full suite). Every test still builds
// its own window, view models and fakes through TestHost.
[assembly: AvaloniaTestIsolation(AvaloniaTestIsolationLevel.PerAssembly)]

namespace SeekAndDecode.UI.Tests;

public static class TestAppBuilder
{
    // Real Skia rendering (not the headless drawing stub) so screenshots show the actual pixels.
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<SeekAndDecode.App.App>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}
