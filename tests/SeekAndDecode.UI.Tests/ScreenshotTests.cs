using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using SeekAndDecode.App.ViewModels;
using SeekAndDecode.Core.Listing;
using DisplayBackground = SeekAndDecode.Core.Pixelmap.DisplayBackground;
using TileNumbering = SeekAndDecode.Core.Pixelmap.TileNumbering;
using SeekAndDecode.Core.Settings;

namespace SeekAndDecode.UI.Tests;

/// <summary>
/// spec/20: key screens rendered at FHD@100%, FHD@150% and 4K@200%, compared with the committed baselines in tests/ui-snapshots
/// (with a tolerance). Rendered images are always written to tests/ui-snapshots/actual/ for review.
/// Baselines are updated only on purpose: run with SAD_UPDATE_SNAPSHOTS=1.
/// </summary>
public class ScreenshotTests
{
    /// <summary>A pixel counts as different when a channel differs by more than this.</summary>
    private const int ChannelTolerance = 24;

    /// <summary>Maximum share of different pixels (anti-aliasing noise).</summary>
    internal const double MaxDifferentShare = 0.002;

    public static TheoryData<string, int, int, double> Screens => new()
    {
        { "files", 1920, 1080, 1.0 },
        { "files", 1920, 1080, 1.5 },
        { "files", 3840, 2160, 2.0 },
        { "files-collapsed", 1920, 1080, 1.0 },
        { "files-collapsed", 3840, 2160, 2.0 },
        { "files-panel", 1920, 1080, 1.0 },
        { "files-queue", 1920, 1080, 1.0 },
        { "files-queue", 1280, 720, 1.0 },
        { "files-queue", 1024, 720, 1.0 },
        { "files-converted", 1280, 720, 1.0 },
        { "files-list", 1920, 1080, 1.0 },
        { "files-list", 1920, 1080, 1.5 },
        { "files-list", 3840, 2160, 2.0 },
        { "files-highlight", 1920, 1080, 1.0 },
        { "files-all-columns", 1280, 720, 1.0 },
        { "files-actions-closed", 1280, 720, 1.0 },
        { "files-locked", 1280, 720, 1.0 },
        { "files-analysing", 1280, 720, 1.0 },
        { "files-media-filter", 1280, 720, 1.0 },
        { "settings-highlight", 1920, 1500, 1.0 },
        { "files-accepted", 1280, 720, 1.0 },
        { "settings-filename-alerts", 1920, 1500, 1.0 },
        { "settings-players", 1920, 1500, 1.0 },
        { "settings-notifications", 1920, 1500, 1.0 },
        { "files-alerts-only", 1920, 1080, 1.0 },
        { "files-file-folders", 1920, 1080, 1.0 },
        { "files-by-group", 1280, 720, 1.0 },
        { "files-export-rejected", 1280, 720, 1.0 },
        { "files-no-alerts", 1920, 1080, 1.0 },
        { "files-notice-success", 1280, 720, 1.0 },
        { "files-notice-action", 1280, 720, 1.0 },
        { "files-notice-long", 1280, 720, 1.0 },
        { "files-notice-long", 960, 600, 1.0 },
        { "files-notice-warning-panel", 1920, 1080, 1.0 },
        { "files-watch", 1280, 720, 1.0 },
        { "files", 960, 600, 1.0 },
        { "cutter", 1920, 1080, 1.0 },
        { "cutter", 1280, 720, 1.0 },
        { "cutter", 1100, 700, 1.0 },
        { "cutter", 3840, 2160, 2.0 },
        { "cutter-audio", 1920, 1080, 1.0 },
        { "slideshow", 1280, 720, 1.0 },
        { "slideshow", 1920, 1080, 1.0 },
        { "slideshow", 3840, 2160, 2.0 },
        { "slideshow-audio-queue", 1920, 1080, 1.0 },
        { "files-importpath", 1920, 1080, 1.0 },
        { "files-importpath-servers", 1920, 1080, 1.0 },
        { "files-skipped", 1920, 1080, 1.5 },
        { "files-clear", 1920, 1080, 1.0 },
        { "files-filter", 1920, 1080, 1.0 },
        { "files-filter", 1280, 720, 1.0 },
        { "files-rename", 1920, 1080, 1.0 },
        { "files-rename", 1280, 720, 1.0 },
        { "files-rename-basic", 1920, 1080, 1.0 },
        { "files-transfer", 1280, 720, 1.0 },
        { "mapbuilder-display", 1920, 1080, 1.0 },
        { "mapbuilder-display", 1280, 720, 1.0 },
        { "mapbuilder-display", 3840, 2160, 2.0 },
        { "mapbuilder-display-options", 1920, 1080, 1.5 },
        { "mapbuilder-screen", 1920, 1080, 1.5 },
        { "mapbuilder-screen", 1280, 720, 1.0 },
        { "mapbuilder-screen", 3840, 2160, 2.0 },
        { "mapbuilder-screen-options", 1920, 1080, 1.0 },
        { "timecoder", 1920, 1080, 1.0 },
        { "timecoder", 1920, 1080, 1.5 },
        { "timecoder", 3840, 2160, 2.0 },
        { "timecoder-batch", 1920, 1080, 1.0 },
        { "timecoder-read", 1920, 1080, 1.0 },
        { "timecoder-read", 1920, 1080, 1.5 },
        { "timecoder-read", 3840, 2160, 2.0 },
        { "settings", 1920, 1080, 1.0 },
        { "settings-custom", 1920, 1080, 1.5 },
        { "settings-network", 1920, 1080, 1.0 },
        { "settings-collapsed", 1920, 1080, 1.0 },
        { "guide", 1920, 1080, 1.0 },
        { "guide-search", 1280, 720, 1.0 },
        { "guide-files", 1920, 1080, 1.0 },
        { "guide-part", 1280, 720, 1.0 },
        { "minigame", 1920, 1080, 1.0 },
        { "minigame-placeholder", 1280, 720, 1.0 },
        { "bugreport", 1920, 1080, 1.0 },
        { "bugreport", 1280, 720, 1.0 },
        { "diagnostics", 1920, 1080, 1.0 },
        { "diagnostics", 3840, 2160, 2.0 },
        { "error", 1920, 1080, 1.0 },
        { "about", 1920, 1080, 1.0 },
        { "import-settings", 1280, 720, 1.0 },
        { "import-settings", 1920, 1080, 1.0 },
        { "import-settings-confirm", 1280, 720, 1.0 },
        { "import-settings-summary", 1280, 720, 1.0 },
        { "log-docked", 1280, 720, 1.0 },
    };

    [AvaloniaTheory]
    [MemberData(nameof(Screens))]
    public void Screen_matches_baseline(string screen, int pixelWidth, int pixelHeight, double scale)
    {
        var host = new TestHost(minigame: screen.StartsWith("minigame", StringComparison.Ordinal)); // the panel is hidden while no game exists (M6-12)
        Arrange(host, screen);
        host.Window.Width = pixelWidth / scale;
        host.Window.Height = pixelHeight / scale;
        host.Window.Show();
        host.Window.SetRenderScaling(scale);
        host.Settle();
        AfterShow(host, screen);

        using var frame = host.Window.CaptureRenderedFrame() ?? throw new InvalidOperationException("No frame rendered");
        host.Window.Close();

        Assert.Equal(new PixelSize(pixelWidth, pixelHeight), frame.PixelSize);
        var name = $"{screen}_{pixelWidth}x{pixelHeight}@{scale * 100:0}.png";
        var actualPath = Path.Combine(SnapshotFolder, "actual", name);
        Directory.CreateDirectory(Path.GetDirectoryName(actualPath)!);
        frame.Save(actualPath, PngBitmapEncoderOptions.Default);

        var baselinePath = Path.Combine(SnapshotFolder, name);
        if (Environment.GetEnvironmentVariable("SAD_UPDATE_SNAPSHOTS") == "1")
        {
            File.Copy(actualPath, baselinePath, overwrite: true);
            return;
        }

        Assert.True(File.Exists(baselinePath), $"Missing baseline {baselinePath}. Review {actualPath} and run with SAD_UPDATE_SNAPSHOTS=1 to accept it.");
        // Compare two decoded PNGs: the captured frame and a decoded file can use different pixel layouts.
        using var actual = new Bitmap(actualPath);
        using var baseline = new Bitmap(baselinePath);
        var share = DifferentShare(actual, baseline);
        Assert.True(share <= MaxDifferentShare, $"{name}: {share:P2} of the pixels differ from the baseline (limit {MaxDifferentShare:P2}). Compare {actualPath}.");
    }


    private static void Arrange(TestHost host, string screen)
    {
        var vm = host.ViewModel;
        switch (screen)
        {
            case "files":
                break;
            case "files-collapsed":
                vm.IsSidebarCollapsed = true;
                break;
            case "files-panel":
                vm.Files.IsConversionPanelExpanded = true;
                break;
            case "files-queue":
                FillQueue(host);
                break;
            case "files-converted":
                FillQueue(host);
                host.Runner.Finish(host.Runner.Started.First());
                TestHost.RunUntil(() => vm.Files.Rows.Any(r => r.IsConverted));
                vm.Files.IsConversionPanelExpanded = false;
                break;
            case "files-list":
                FillList(host);
                break;
            case "files-actions-closed":
                FillList(host);
                vm.Files.ActionsCollapsed = true;
                break;
            case "files-accepted":
                host.Lister.File(@"\\10.0.10.100\share\Show 2026\Day 1\corrupt_clip.mp4", 4_096);
                FillList(host);
                host.Settings.Update(s => s with
                {
                    Highlight = new SeekAndDecode.Core.Media.HighlightSettings
                    {
                        Groups = new([new("Final", true, "#66E04C", new([new(SeekAndDecode.Core.Media.MediaField.VideoCodec, FilterOperator.Is, "HAP Q", "")]))]),
                        Rules = new([new(SeekAndDecode.Core.Media.MediaField.Resolution, FilterOperator.Is, "1920x1080", "", "#FF9933")]),
                    },
                });
                break;
            case "files-highlight":
                host.Lister.File(@"\\10.0.10.100\share\Show 2026\Day 1\corrupt_clip.mp4", 4_096);
                FillList(host);
                host.Settings.Update(s => s with
                {
                    Highlight = new SeekAndDecode.Core.Media.HighlightSettings
                    {
                        Rules = new(
                        [
                            new(SeekAndDecode.Core.Media.MediaField.VideoCodec, FilterOperator.Is, "HAP Q", "", "#4DD8FF"),
                            new(SeekAndDecode.Core.Media.MediaField.Resolution, FilterOperator.Is, "1920x1080", "", "#66E04C"),
                            new(SeekAndDecode.Core.Media.MediaField.FrameRate, FilterOperator.Is, "29.97", "", "#FF66CC"),
                        ]),
                    },
                });
                break;
            case "files-all-columns":
                FillList(host);
                foreach (var choice in vm.Files.ColumnChoices)
                {
                    choice.IsVisible = true;
                }

                break;
            case "files-locked":
                // Video codec moved after Name and locked there, the last two columns locked at the right; the list scrolled sideways (M5-12, R5-2)
                FillList(host);
                foreach (var choice in vm.Files.ColumnChoices)
                {
                    choice.IsVisible = true;
                }

                vm.Files.MoveColumn(ListColumn.VideoCodec, 1);
                vm.Files.LockColumns(ListColumn.VideoCodec);
                var (lastColumn, beforeLast) = (vm.Files.Columns.Visible[^1].Column, vm.Files.Columns.Visible[^2].Column);
                vm.Files.LockColumnsRight(lastColumn); // requests 6: Lock Right moves the column to the far right, so two make a block of two
                vm.Files.LockColumnsRight(beforeLast);
                break;
            case "files-analysing":
                host.Prober.Hold = true;
                FillList(host);
                break;
            case "files-media-filter":
                host.Lister.File(@"\\10.0.10.100\share\Show 2026\Day 1\corrupt_clip.mp4", 4_096);
                FillList(host);
                host.SettleAnalysis();
                vm.Files.AddConditionCommand.Execute(null);
                vm.Files.FilterConditions[0].SelectedField = FilterConditionViewModel.FieldChoices.First(c => c.Value == FilterField.VideoCodec);
                vm.Files.FilterConditions[0].SelectedOperator = vm.Files.FilterConditions[0].OperatorChoices.First(c => c.Value == FilterOperator.Is);
                vm.Files.FilterConditions[0].Value = "HAP Q";
                vm.Files.IsFilterPanelVisible = true;
                break;
            case "files-alerts-only":
                FillList(host);
                vm.Files.ShowOnlyAlerts = true;
                break;
            case "files-export-rejected":
                FillList(host);
                host.Settings.Update(s => s with
                {
                    Highlight = new SeekAndDecode.Core.Media.HighlightSettings
                    {
                        Groups = new([new("Final", true, "#66E04C", new([new(SeekAndDecode.Core.Media.MediaField.VideoCodec, FilterOperator.Is, "HAP Q", "")]))]),
                    },
                });
                host.SettleAnalysis();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                vm.Files.RequestExportRejectedCommand.Execute(null);
                break;

            case "files-by-group":
                host.Lister.File(@"\\10.0.10.100\share\Show 2026\Day 1\corrupt_clip.mp4", 4_096);
                FillList(host);
                host.Settings.Update(s => s with
                {
                    Highlight = new SeekAndDecode.Core.Media.HighlightSettings
                    {
                        Groups = new(
                        [
                            new("Final", true, "#66E04C", new([new(SeekAndDecode.Core.Media.MediaField.VideoCodec, FilterOperator.Is, "HAP Q", "")])),
                            new("Proxy", true, "#FF9933", new([new(SeekAndDecode.Core.Media.MediaField.VideoCodec, FilterOperator.Is, "H.264", "")])),
                        ]),
                    },
                });
                vm.Files.ListView = SeekAndDecode.Core.Listing.ListViewMode.ByGroup;
                break;
            case "files-file-folders":
                FillList(host);
                vm.Files.ListView = SeekAndDecode.Core.Listing.ListViewMode.FileFolders;
                break;
            case "files-notice-success":
                host.Lister.File(@"D:\Clips\a.mp4").File(@"D:\Clips\b.mp4");
                host.Import(@"D:\Clips");
                vm.Files.Notice.Show("Renamed \"a.mp4\" to \"b.mp4\".", NoticeKind.Success);
                break;
            case "files-notice-action":
                host.Lister.File(@"D:\Clips\a.mp4").File(@"D:\Clips\b.mp4");
                host.Import(@"D:\Clips");
                vm.Files.Notice.Show(@"2 files saved to D:\Exports\checked-files.csv.", NoticeKind.Success, "Open folder", () => { });
                break;
            case "files-notice-long":
                for (var i = 0; i < 40; i++)
                {
                    host.Lister.File($@"D:\Clips\clip{i:00}.mp4");
                }

                host.Import(@"D:\Clips");
                vm.Files.Notice.Show("Could not rename \"a very long file name of a clip from the shooting day.mov\": the file is open in another program, close it there and try again; nothing was changed and the old name stays in the list until you try again from the list or from the dialog.", NoticeKind.Error);
                break;
            case "files-watch":
                host.Lister.File(@"D:\Delivery\a.mp4").File(@"D:\Delivery\b.mov").File(@"D:\Delivery\gone.mp4").File(@"E:\Archive\old.png");
                foreach (var folder in new[] { @"D:\Delivery", @"E:\Archive" })
                {
                    host.Picker.WatchFolder = folder;
                    vm.Files.AddWatchFolderCommand.Execute(null);
                    host.WaitForWatch();
                }

                vm.Files.WatchFolders[1].Watching = false;
                host.Lister.File(@"D:\Delivery\new.mp4").File(@"D:\Delivery\copying.mov").Delete(@"D:\Delivery\gone.mp4");
                host.FileStates.States[@"D:\Delivery\copying.mov"] = (new SeekAndDecode.Core.Listing.FileStamp(1000, default), false);
                host.ViewModel.Files.WatchFolders[0].RefreshCommand.Execute(null);
                host.WaitForWatch();
                vm.Files.ExpandAllCommand.Execute(null);
                break;
            case "files-notice-warning-panel":
                host.Lister.File(@"D:\Clips\a.mp4");
                host.Import(@"D:\Clips");
                vm.ToggleConversionPanelCommand.Execute(null);
                vm.Files.Notice.Show("Check the files to rename first.", NoticeKind.Warning);
                break;
            case "timecoder":
                host.Lister.Dir(@"D:\LTC");
                vm.NavigateCommand.Execute(vm.Timecoder);
                vm.Timecoder.OutputFolder = @"D:\LTC";
                TestHost.RunUntil(() => vm.Timecoder.CanAddToQueue);
                break;
            case "timecoder-batch":
                // Batch and Advanced open, three jobs queued, then a length that makes the files overlap (warning)
                host.Lister.Dir(@"D:\LTC");
                vm.NavigateCommand.Execute(vm.Timecoder);
                vm.Timecoder.OutputFolder = @"D:\LTC";
                vm.Timecoder.SelectedRate = SeekAndDecode.Core.Ltc.LtcRateInfo.Of(SeekAndDecode.Core.Ltc.LtcFrameRate.Fps29_97Df);
                vm.Timecoder.StartText = "01:00:00;00";
                vm.Timecoder.IsBatchOpen = true;
                vm.Timecoder.BatchFiles = 3;
                vm.Timecoder.IsAdvancedOpen = true;
                vm.Timecoder.UserBitsText = "20261208";
                TestHost.RunUntil(() => vm.Timecoder.CanAddToQueue);
                vm.Timecoder.AddToQueueCommand.Execute(null);
                TestHost.RunUntil(() => vm.Files.RenderQueue!.Jobs.Count == 3);
                vm.Timecoder.DurationText = "02:00:00;00";
                break;
            case "timecoder-read":
                // A MOV with two audio tracks read on its right channel: start, jump, backward part, declared timecode
                host.LtcReader.Info = FakeLtcReader.Stereo(@"D:\Show\camera A.mov", new SeekAndDecode.Infrastructure.Ltc.LtcAudioTrack(1, 2, "AAC", 48000, 2));
                host.LtcReader.Result = FakeLtcReader.TenMinutes();
                host.Picker.MediaFile = @"D:\Show\camera A.mov";
                vm.NavigateCommand.Execute(vm.Timecoder);
                vm.Timecoder.SelectedTool = SeekAndDecode.Core.Settings.TimecoderTool.Read;
                vm.Timecoder.Read.BrowseCommand.Execute(null);
                TestHost.RunUntil(() => vm.Timecoder.Read.SelectedTrack is not null);
                vm.Timecoder.Read.IsRight = true;
                vm.Timecoder.Read.ReadCommand.Execute(null);
                TestHost.RunUntil(() => vm.Timecoder.Read.HasResult);
                break;
            case "slideshow":
            case "slideshow-audio-queue":
                // Mixed items with own settings on the second, a fade too long for the audio file; or an MP3 export with a job queued
                host.Lister.Dir(@"D:\Shows");
                foreach (var (name, info) in new (string, SeekAndDecode.Core.Media.MediaInfo)[]
                {
                    ("title card.png", new() { Kind = MediaKind.Image, Width = 1920, Height = 1080 }),
                    ("drone flight.mov", new() { Kind = MediaKind.Video, Width = 3840, Height = 2160, DurationSeconds = 12.5, HasAudio = true }),
                    ("logo with alpha.png", new() { Kind = MediaKind.Image, Width = 800, Height = 800, HasAlpha = true }),
                    ("applause.wav", new() { Kind = MediaKind.Audio, DurationSeconds = 1.5, HasAudio = true }),
                    ("closing.mov", new() { Kind = MediaKind.Video, Width = 1920, Height = 1080, DurationSeconds = 8, HasAudio = false }),
                })
                {
                    host.Lister.File(@"D:\Media\" + name);
                    host.Prober.Results[@"D:\Media\" + name] = info;
                }

                vm.NavigateCommand.Execute(vm.Slideshow);
                vm.Slideshow.OutputFolder = @"D:\Shows";
                vm.Slideshow.AddPaths([@"D:\Media\title card.png", @"D:\Media\drone flight.mov", @"D:\Media\logo with alpha.png", @"D:\Media\applause.wav", @"D:\Media\closing.mov"]);
                host.WaitForImport();
                host.SettleAnalysis();
                TestHost.RunUntil(() => vm.Slideshow.Items.All(r => r.State == SeekAndDecode.Core.Listing.MediaProbeState.Done));
                vm.Slideshow.CrossfadeSeconds = 1;
                vm.Slideshow.SelectedItem = vm.Slideshow.Items[1];
                vm.Slideshow.OwnLength.IsOwn = true;
                vm.Slideshow.OwnLength.Value = 6;
                vm.Slideshow.OwnShape.IsOwn = true;
                vm.Slideshow.OwnShape.Selected = vm.Slideshow.OwnShape.Choices[1];
                if (screen == "slideshow")
                {
                    vm.Slideshow.FadeInSeconds = 1;
                    break;
                }

                vm.Slideshow.CrossfadeSeconds = 0.5m;
                vm.Slideshow.IsAudio = true;
                vm.Slideshow.SelectedAudioFormat = SeekAndDecode.App.ViewModels.SlideshowPageViewModel.AudioFormats[1];
                vm.Slideshow.FileName = "show sound";
                TestHost.RunUntil(() => vm.Slideshow.CanAddToQueue);
                vm.Slideshow.AddToQueueCommand.Execute(null);
                TestHost.RunUntil(() => vm.Files.RenderQueue!.Jobs.Count == 1);
                break;
            case "cutter":
            case "cutter-audio":
            {
                // A 10 s interview with three parts (one overlapping, one join a crossfade) and a mark waiting; or a song with its waveform
                host.Lister.File(@"D:\Media\interview.mov").File(@"D:\Media\song.wav");
                host.Prober.Results[@"D:\Media\interview.mov"] = new()
                {
                    Kind = MediaKind.Video, Width = 640, Height = 360, DurationSeconds = 10, FrameRate = 25, FrameRateFraction = "25/1", HasAudio = true,
                    VideoCodec = "H.264", AudioCodec = "AAC", SampleRate = 48_000,
                };
                host.Prober.Results[@"D:\Media\song.wav"] = new() { Kind = MediaKind.Audio, DurationSeconds = 200, HasAudio = true, AudioCodec = "PCM 16 bit", SampleRate = 48_000 };
                host.Frames.FrameCounts["interview.mov"] = 250;
                host.Frames.Sizes["interview.mov"] = new SeekAndDecode.Core.Frames.PixelSize(640, 360);
                vm.NavigateCommand.Execute(vm.Cutter);
                var page = vm.Cutter;
                page.OpenPath(screen == "cutter" ? @"D:\Media\interview.mov" : @"D:\Media\song.wav");
                host.WaitForImport();
                host.SettleAnalysis();
                TestHost.RunUntil(() => page.IsReady);
                if (screen == "cutter-audio")
                {
                    TestHost.RunUntil(() => page.Waveform is not null);
                    foreach (var (a, b) in new[] { (12.5, 47.25), (95.0, 131.4) })
                    {
                        page.SeekTo(a, final: true);
                        page.SetInCommand.Execute(null);
                        page.SeekTo(b, final: true);
                        page.SetOutCommand.Execute(null);
                    }

                    page.FadeOutSeconds = 2;
                    page.SelectedJoin = SeekAndDecode.App.ViewModels.CutterPageViewModel.JoinKinds[1];
                    // Zoomed in twice around the cursor (90 s to 140 s, decision M5f-10), the second part's length being typed (M5f-11)
                    page.SelectedRow = page.Rows[1];
                    page.SeekTo(120, final: true);
                    page.ZoomInCommand.Execute(null);
                    page.ZoomInCommand.Execute(null);
                    page.Rows[1].BeginEdit(SeekAndDecode.Core.Cutter.CutPartField.Length);
                    break;
                }

                TestHost.RunUntil(() => page.Frames.Index.IsComplete && page.Frames.Image is not null);
                foreach (var (a, b) in new[] { (25, 74), (125, 174), (150, 199) })
                {
                    page.Frames.ShowFrame(a, backFill: false);
                    TestHost.RunUntil(() => page.Frames.Current == a && page.Frames.Image is not null && Math.Abs(page.Position - (a / 25.0)) < 1e-6);
                    page.SetInCommand.Execute(null);
                    page.Frames.ShowFrame(b, backFill: false);
                    TestHost.RunUntil(() => page.Frames.Current == b && Math.Abs(page.Position - (b / 25.0)) < 1e-6);
                    page.SetOutCommand.Execute(null);
                }

                page.Rows[0].SelectedJoin = SeekAndDecode.App.ViewModels.CutterPartRowViewModel.JoinChoices[2];
                page.Rows[0].CrossfadeSeconds = 0.5m;
                page.Rows[1].SelectedJoin = SeekAndDecode.App.ViewModels.CutterPartRowViewModel.JoinChoices[3]; // the longest join name, with its two fade boxes
                page.FadeInSeconds = 1;
                page.Frames.ShowFrame(212, backFill: false);
                TestHost.RunUntil(() => page.Frames.Current == 212 && page.Frames.Image is not null);
                page.SetInCommand.Execute(null);
                break;
            }
            case "files-no-alerts":
                host.Lister.File(@"D:\Clean\a.png").File(@"D:\Clean\b.png");
                host.Import(@"D:\Clean");
                vm.Files.ShowOnlyAlerts = true;
                break;
            case "files-importpath":
                vm.Files.ShowImportPathCommand.Execute(null);
                vm.Files.ImportPathText = "10.0.10.100";
                vm.Files.ConfirmImportPathCommand.Execute(null);
                break;
            case "files-importpath-servers":
                RunToEnd(host.Network.SaveAsync("10.0.10.100", "editor", "pw"));
                RunToEnd(host.Network.SaveAsync("nas.local", @"STUDIO\video", "pw"));
                host.Settings.Update(s => s with { Import = s.Import with { SavedPaths = new([@"\\nas.local\media\Show 2026", @"D:\Media"]) } });
                vm.Files.ShowImportPathCommand.Execute(null);
                vm.Files.SelectedSavedServer = "nas.local";
                break;
            case "files-skipped":
                FillList(host);
                vm.Files.ShowSkippedCommand.Execute(null);
                break;
            case "files-filter":
                FillList(host);
                host.Settings.Update(s => s with { Filters = new() { Saved = new([new SavedFilter("Big video", ListFilter.Empty)]) } });
                vm.Files.ToggleFilterPanelCommand.Execute(null);
                vm.Files.FilterConditions[0].Value = "clip";
                vm.Files.AddConditionCommand.Execute(null);
                vm.Files.FilterConditions[1].SelectedField = App.ViewModels.FilterConditionViewModel.FieldChoices[4];
                vm.Files.FilterConditions[1].SelectedOperator = vm.Files.FilterConditions[1].OperatorChoices[2];
                vm.Files.FilterConditions[1].Value = "1 MB";
                vm.Files.FilterConditions[1].Value2 = "2 GB";
                break;
            case "files-rename":
                FillList(host);
                vm.Files.CheckAllCommand.Execute(null);
                // Not the emoji name: in text boxes the headless font fallback draws it in colour or as a plain glyph depending on which
                // tests ran before (flaky baseline); the list screenshots still show it
                vm.Files.List.SetChecked(vm.Files.List.Files.First(f => f.Name.StartsWith("sting", StringComparison.Ordinal)), false);
                vm.Files.InvertCheckedCommand.Execute(null); // refresh the counts through a command, then back
                vm.Files.InvertCheckedCommand.Execute(null);
                vm.Files.ShowFixNamesCommand.Execute(null);
                vm.Files.RenameNumbering = true;
                break;
            case "files-transfer":
                FillList(host);
                foreach (var name in new[] { "clip_001.mov", "clip_002.mov", "backdrop.png" })
                {
                    vm.Files.List.SetChecked(vm.Files.List.Files.First(f => f.Name == name), true);
                }

                vm.Files.InvertCheckedCommand.Execute(null); // refresh the counts through a command, then back
                vm.Files.InvertCheckedCommand.Execute(null);
                host.Transfer.Existing.Add(@"D:\Delivery\clip_002.mov");
                vm.Files.ShowMoveCommand.Execute(null);
                vm.Files.TransferFolder = @"D:\Delivery";
                TestHost.RunUntil(() => !vm.Files.IsTransferChecking && vm.Files.TransferSummary.Contains("to move", StringComparison.Ordinal));
                break;
            case "files-rename-basic":
                FillList(host);
                vm.Files.List.SetChecked(vm.Files.List.Files.First(f => f.Name.StartsWith("clip_001", StringComparison.Ordinal)), true);
                vm.Files.ShowRenameCommand.Execute(null);
                vm.Files.RenameBaseName = "Interview day 1";
                break;
            case "log-docked":
                FillList(host);
                host.Log.HideFromPanel = m => m.StartsWith("Sidebar artwork rendered", StringComparison.Ordinal);
                host.Log.Tail = """
                    2026-11-04 11:59:00.000 +01:00 [INFO ] 1 Seek and Decode 0.2.0 starting (OS Microsoft Windows NT 10.0.26100.0, 8 cores).
                    2026-11-04 11:59:00.120 +01:00 [INFO ] 1 Settings: file.
                    2026-11-04 11:59:03.450 +01:00 [WARN ] 1 Import: 2 files skipped (not media).
                    2026-11-04 11:59:09.800 +01:00 [ERROR] 1 Not renamed: D:\Audio\music_bed.wav -> music_bed_001.wav: Open in Adobe Audition (Audition.exe)
                        System.IO.IOException: The process cannot access the file because it is being used by another process.
                    2026-11-04 11:59:12.010 +01:00 [INFO ] 1 Renamed: D:\Audio\sting.mp3 -> sting_001.mp3

                    """;
                vm.Log.IsOpen = true;
                break;
            case "import-settings" or "import-settings-confirm" or "import-settings-summary":
            {
                // File > Import settings (spec/10): a file from another PC, some groups opened
                host.FileSystem.WriteAllTextDurable(TestHost.ExeFolder + @"\" + SeekAndDecode.Core.Settings.Transfer.SettingsTransfer.FileName,
                    SeekAndDecode.Core.Settings.Transfer.SettingsTransfer.Encode(SettingsTransferUiTests.OtherPc()));
                host.Picker.SettingsImportPath = TestHost.ExeFolder + @"\" + SeekAndDecode.Core.Settings.Transfer.SettingsTransfer.FileName;
                SettingsTransferUiTests.OpenImport(host);
                foreach (var group in vm.Transfer.Groups.Where(g => g.Id is "appearance" or "highlight" or "storage"))
                {
                    group.IsExpanded = true;
                }

                if (screen != "import-settings")
                {
                    vm.Transfer.ApplyImportCommand.Execute(null);
                }

                if (screen == "import-settings-summary")
                {
                    vm.Transfer.ConfirmImportCommand.Execute(null);
                    TestHost.RunUntil(() => vm.Transfer.Step == SettingsTransferStep.Summary);
                }

                break;
            }

            case "files-clear":
                FillList(host);
                vm.Files.RequestClearCommand.Execute(null);
                break;
            case "mapbuilder-display-options":
            {
                // The pixl Grid example (decision M5b-4): 15 x 4 tiles of 84 x 168 with physical size, both logos, and a second display with a solid background.
                vm.NavigateCommand.Execute(vm.MapBuilder);
                var display = vm.MapBuilder.Display;
                host.Logos.Images["D:/logos/logo.png"] = FakeLogoLoader.Solid(120, 120, new SeekAndDecode.Core.Pixelmap.PatternColor(200, 200, 200));
                host.PixelmapDialogs.OpenPath = "D:/logos/logo.png";
                var first = display.SelectedDisplay!;
                first.Name = "upstage";
                first.TileWidth = 84;
                first.TileHeight = 168;
                first.Columns = 15;
                first.Rows = 4;
                first.TileWidthMm = 500;
                first.TileHeightMm = 1000;
                first.CornerLogoOn = true;
                first.CenterLogoOn = true;
                first.CornerScale = 50;
                display.AddDisplayCommand.Execute(null);
                var side = display.SelectedDisplay!;
                side.Name = "Side";
                side.Columns = 3;
                side.Rows = 2;
                side.BackgroundChoice = DisplayRowViewModel.BackgroundChoices.First(c => c.Value.Background == DisplayBackground.Solid);
                display.NumberingChoice = DisplayBuilderViewModel.NumberingChoices.First(c => c.Value == TileNumbering.Serpentine);
                display.SelectedDisplay = first;
                break;
            }
            case "mapbuilder-display":
                vm.NavigateCommand.Execute(vm.MapBuilder);
                break;
            case "guide":
                vm.NavigateCommand.Execute(vm.Guide);
                break;
            case "guide-files":
                vm.NavigateCommand.Execute(vm.Guide);
                vm.Guide.Open("Files and Conversion");
                break;
            case "minigame":
                vm.Minigame.ToggleCommand.Execute(null);
                break;
            case "minigame-placeholder":
                vm.Minigame.ToggleCommand.Execute(null);
                vm.Minigame.DismissNoteCommand.Execute(null);
                break;
            case "guide-part":
                vm.NavigateCommand.Execute(vm.Guide);
                vm.Guide.Open("Renaming files");
                break;
            case "guide-search":
                vm.NavigateCommand.Execute(vm.Guide);
                vm.Guide.SearchText = "rename";
                break;
            case "about":
                vm.ShowAboutCommand.Execute(null);
                break;
            case "bugreport":
                vm.NavigateCommand.Execute(vm.BugReport);
                vm.BugReport.ReportTitle = "Rename skips";
                vm.BugReport.SaveCommand.Execute(null); // shows what is missing
                break;
            case "mapbuilder-screen":
                vm.NavigateCommand.Execute(vm.MapBuilder);
                vm.MapBuilder.SelectedTab = MapBuilderTab.Screen;
                break;
            case "mapbuilder-screen-options":
            {
                // Six projectors fitted to a target that whole pixels cannot give exactly (best fit with residual), projector colours, linear masks.
                vm.NavigateCommand.Execute(vm.MapBuilder);
                vm.MapBuilder.SelectedTab = MapBuilderTab.Screen;
                var sb = vm.MapBuilder.Screen;
                sb.ScreenName = "Hall B";
                sb.Columns = 3;
                sb.Rows = 2;
                sb.ModeChoice = ScreenBuilderViewModel.ModeChoices[1];
                sb.TargetWidth = 5377;
                sb.TargetHeight = 2052;
                sb.ScreenWidthM = 12;
                sb.BackgroundChoice = ScreenBuilderViewModel.BackgroundChoices.First(c => c.Label == "50% Projector colours");
                sb.CurveChoice = ScreenBuilderViewModel.CurveChoices[1];
                break;
            }
            case "settings":
                vm.NavigateCommand.Execute(vm.Settings);
                break;
            case "settings-network":
                vm.NavigateCommand.Execute(vm.Settings);
                RunToEnd(host.Network.SaveAsync("10.0.10.100", "editor", "pw"));
                RunToEnd(host.Network.SaveAsync("nas.local", @"STUDIO\video", "pw"));
                vm.Settings.NetworkShares.ServerText = "10.0.10";
                vm.Settings.NetworkShares.SaveCommand.Execute(null);
                break;
            case "settings-highlight":
            {
                vm.NavigateCommand.Execute(vm.Settings);
                vm.Settings.IsNetworkSharesExpanded = false;
                vm.Settings.IsAppearanceExpanded = false;
                vm.Settings.IsFilenameAlertsExpanded = false;
                var rules = vm.Settings.HighlightRules;
                rules.Master.AddRuleCommand.Execute(null);
                rules.Master.Rules[0].SelectedField = MediaRuleViewModel.FieldChoices.First(c => c.Value == SeekAndDecode.Core.Media.MediaField.FrameRate);
                rules.Master.Rules[0].Value = "50";
                rules.AddGroupCommand.Execute(null);
                rules.Groups[0].Rules[0].Value = "HAP Q";
                rules.Groups[0].Name = "Final";
                rules.AddGroupCommand.Execute(null);
                rules.Groups[1].Rules[0].Value = "H.264";
                rules.Groups[1].Name = "Proxy";
                rules.Groups[1].IsEnabled = false;
                rules.AddGroupCommand.Execute(null);
                rules.Groups[2].Colors.IsOpen = true;
                rules.AddRuleCommand.Execute(null);
                rules.Rules[0].Value = "HAP Q";
                rules.Rules[0].Colors.SelectCommand.Execute(rules.Rules[0].Colors.Choices.First(c => c.Name == "Sky"));
                rules.AddRuleCommand.Execute(null);
                rules.Rules[1].SelectedField = HighlightRuleViewModel.FieldChoices.First(c => c.Value == SeekAndDecode.Core.Media.MediaField.Width);
                rules.Rules[1].SelectedOperator = rules.Rules[1].OperatorChoices.First(c => c.Value == FilterOperator.Between);
                rules.Rules[1].Value = "1280";
                rules.Rules[1].Value2 = "1920";
                rules.Rules[1].Colors.SelectCommand.Execute(rules.Rules[1].Colors.Choices.First(c => c.Name == "Orange"));
                rules.Rules[1].Colors.IsOpen = true;
                break;
            }

            case "settings-filename-alerts":
                vm.NavigateCommand.Execute(vm.Settings);
                vm.Settings.IsNetworkSharesExpanded = false;
                vm.Settings.IsAppearanceExpanded = false;
                vm.Settings.IsHighlightRulesExpanded = false;
                vm.Settings.FilenameAlerts.CheckMaxNameLength = true;
                vm.Settings.FilenameAlerts.CustomPattern = "take[0-9";
                vm.Settings.FilenameAlerts.TestName = "My clip (final) caf" + "\u00E9.mp4";
                break;
            case "settings-notifications":
                vm.NavigateCommand.Execute(vm.Settings);
                vm.Settings.IsNetworkSharesExpanded = false;
                vm.Settings.IsAppearanceExpanded = false;
                vm.Settings.IsHighlightRulesExpanded = false;
                vm.Settings.IsFilenameAlertsExpanded = false;
                vm.Settings.IsFilterFieldsExpanded = false;
                vm.Settings.IsPlayersExpanded = false;
                host.Settings.Update(s => s with { Notifications = s.Notifications with { ErrorSound = @"D:\Sounds\Show error.wav" } });
                vm.Settings.Notifications.Load();
                break;
            case "settings-players":
            {
                vm.NavigateCommand.Execute(vm.Settings);
                vm.Settings.IsNetworkSharesExpanded = false;
                vm.Settings.IsAppearanceExpanded = false;
                vm.Settings.IsHighlightRulesExpanded = false;
                vm.Settings.IsFilenameAlertsExpanded = false;
                vm.Settings.IsFilterFieldsExpanded = false;
                var players = vm.Settings.Players;
                players.DefaultPlayerPath = @"C:\Program Files\VideoLAN\VLC\vlc.exe";
                players.AddOverrideCommand.Execute(null);
                players.Overrides[0].Extension = "mov";
                players.Overrides[0].PlayerPath = @"C:\Tools\Hap player\player.exe";
                players.Overrides[0].Arguments = "--fullscreen";
                players.AddOverrideCommand.Execute(null);
                players.Overrides[1].Extension = "wav";
                players.Overrides[1].IsOn = false;
                break;
            }

            case "settings-collapsed":
                vm.NavigateCommand.Execute(vm.Settings);
                vm.Settings.IsAppearanceExpanded = false;
                break;
            case "settings-custom":
                vm.NavigateCommand.Execute(vm.Settings);
                vm.Settings.IsNetworkSharesExpanded = false;
                vm.Settings.IsCustomTheme = true;
                vm.Settings.CustomHex = "#4682B4";
                break;
            case "diagnostics":
                vm.NavigateCommand.Execute(vm.Diagnostics);
                break;
            case "error":
                vm.ShowError("Something went wrong", "Test exception thrown on purpose\n\nThe app keeps running. The details were written to the log.");
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(screen), screen, null);
        }
    }

    /// <summary>A realistic list: a network share by IP and a local folder, flagged names (space, accent, symbols, emoji), checks, a collapsed folder.</summary>
    /// <summary>What needs the window on screen (scrolling).</summary>
    private static void AfterShow(TestHost host, string screen)
    {
        if (screen == "files-locked")
        {
            var list = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(host.Window).OfType<Avalonia.Controls.ListBox>().First(l => l.Name == "FileList");
            var scroller = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(list).OfType<Avalonia.Controls.ScrollViewer>().First();
            scroller.Offset = new Vector(300, 0);
            host.Settle();
        }
    }

    private static void FillList(TestHost host)
    {
        host.Lister
            .File(@"\\10.0.10.100\share\Show 2026\Day 1\clip_001.mov", 1_288_490_189)
            .File(@"\\10.0.10.100\share\Show 2026\Day 1\clip_002.mov", 932_145_331)
            .File(@"\\10.0.10.100\share\Show 2026\Day 1\Intro caf" + "\u00E9 (final).mp4", 48_211_002)
            .File(@"\\10.0.10.100\share\Show 2026\Day 2\loop_A&B.mov", 2_147_483_648)
            .File(@"\\10.0.10.100\share\Show 2026\Day 2\backdrop.png", 8_401_222)
            .File(@"\\10.0.10.100\share\Show 2026\Archive\old_01.mp4", 10_000_000)
            .File(@"\\10.0.10.100\share\Show 2026\readme.txt", 200)
            .File(@"D:\Audio\voice over #2.wav", 52_428_800)
            .File(@"D:\Audio\music_bed.wav", 31_457_280)
            .File(@"D:\Audio\sting " + "\U0001F3B5.mp3", 512_000)
            .File(@"D:\Audio\Thumbs.db", 4_096, FileAttributes.Hidden | FileAttributes.System);
        host.Import(@"\\10.0.10.100\share\Show 2026", @"D:\Audio");
        var files = host.ViewModel.Files;
        files.Rows.Single(r => r.Name == "Day 1").CheckBoxValue = true;
        files.Rows.Single(r => r.Name == "music_bed.wav").CheckBoxValue = true;
        files.ToggleExpandedCommand.Execute(files.Rows.Single(r => r.Name == "Archive"));
        files.SelectedRow = files.Rows.Single(r => r.Name == "loop_A&B.mov");
    }

    /// <summary>The Render Queue panel: one job running, two queued, and files loaded with one that cannot be converted.</summary>
    private static void FillQueue(TestHost host)
    {
        host.Lister
            .File(@"D:\Show\Day 1\clip_001.mp4", 1_288_490_189)
            .File(@"D:\Show\Day 1\clip_002.mp4", 932_145_331)
            .File(@"D:\Show\Day 1\Intro caf" + "\u00E9 (final).mp4", 48_211_002)
            .File(@"D:\Show\Day 2\loop_A&B.mov", 2_147_483_648)
            .File(@"D:\Show\Day 2\backdrop.png", 8_401_222)
            .File(@"D:\Show\Day 2\music_bed.wav", 31_457_280);
        host.Import(@"D:\Show");
        host.SettleAnalysis();
        var files = host.ViewModel.Files;
        var queue = files.RenderQueue!;
        files.Rows.Single(r => r.Name == "Day 1").CheckBoxValue = true;
        files.ConvertCheckedCommand.Execute(null);
        queue.AddToQueueCommand.Execute(null);
        TestHost.RunUntil(() => !queue.AddToQueueCommand.IsRunning);
        queue.StartPauseCommand.Execute(null);
        TestHost.RunUntil(() => host.Runner.Started.Count == 1);
        queue.ClearFilesCommand.Execute(null);
        files.Rows.Single(r => r.Name == "Day 1").CheckBoxValue = false;
        files.Rows.Single(r => r.Name == "Day 2").CheckBoxValue = true;
        files.ConvertCheckedCommand.Execute(null);
        queue.Tick();
    }

    /// <summary>Waits for a UI-thread task without blocking the dispatcher it needs to finish.</summary>
    private static void RunToEnd(Task task) => TestHost.RunUntil(() => task.IsCompleted);

    internal static double DifferentShare(Bitmap actual, Bitmap expected)
    {
        if (actual.PixelSize != expected.PixelSize)
        {
            return 1;
        }

        if (actual.Format != expected.Format)
        {
            throw new InvalidOperationException($"Pixel formats differ: {actual.Format} vs {expected.Format}");
        }

        var a = Pixels(actual);
        var b = Pixels(expected);
        long different = 0;
        for (var i = 0; i < a.Length; i += 4)
        {
            if (Math.Abs(a[i] - b[i]) > ChannelTolerance || Math.Abs(a[i + 1] - b[i + 1]) > ChannelTolerance
                || Math.Abs(a[i + 2] - b[i + 2]) > ChannelTolerance || Math.Abs(a[i + 3] - b[i + 3]) > ChannelTolerance)
            {
                different++;
            }
        }

        return different / (double)(a.Length / 4);
    }

    private static byte[] Pixels(Bitmap bitmap)
    {
        var size = bitmap.PixelSize;
        var stride = size.Width * 4;
        var bytes = new byte[stride * size.Height];
        var handle = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        try
        {
            bitmap.CopyPixels(new PixelRect(size), handle.AddrOfPinnedObject(), bytes.Length, stride);
            return bytes;
        }
        finally
        {
            handle.Free();
        }
    }

    internal static string SnapshotFolder
    {
        get
        {
            for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "global.json")))
                {
                    return Path.Combine(dir.FullName, "tests", "ui-snapshots");
                }
            }

            throw new InvalidOperationException("Repo root not found.");
        }
    }
}
