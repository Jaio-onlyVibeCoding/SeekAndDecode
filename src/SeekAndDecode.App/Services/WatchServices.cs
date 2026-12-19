using SeekAndDecode.Core.Listing;
using SeekAndDecode.Infrastructure.IO;
using SeekAndDecode.Infrastructure.Media;
using SeekAndDecode.Infrastructure.Shell;

namespace SeekAndDecode.App.Services;

/// <summary>What the watch folders of the Files page need from the outside world (spec/30 "Watch folders"); tests pass fakes.</summary>
/// <param name="Changes">Windows change events of the folders.</param>
/// <param name="FileState">Size, date and "opens for reading" of a file that may still be being copied.</param>
/// <param name="Notifier">Windows notifications.</param>
/// <param name="Network">Tells network folders (also read every 60 s) from local ones.</param>
/// <param name="Cache">Analysis results of watched files, apart from the analysis cache.</param>
/// <param name="Coverage">The watched folders, shared with the analysis.</param>
/// <param name="AppIsActive">The main window is the active window (no Windows notification then); called on the UI thread.</param>
/// <param name="UtcNow">The time; tests move it by hand.</param>
/// <param name="LogStore">Where the history of each folder is kept between sessions (decision R2-5); none = only for this session.</param>
public sealed record WatchServices(
    IFolderChangeWatcher Changes, IFileStateReader FileState, IDesktopNotifier Notifier, INetworkPathDetector Network,
    AnalysisCache Cache, WatchCoverage Coverage, Func<bool> AppIsActive, Func<DateTime> UtcNow, IWatchLogStore? LogStore = null);
