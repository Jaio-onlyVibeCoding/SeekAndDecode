using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SeekAndDecode.App.Services;
using SeekAndDecode.App.ViewModels;
using SeekAndDecode.App.Views;
using SeekAndDecode.Core.Settings;
using SeekAndDecode.Infrastructure.Logging;

namespace SeekAndDecode.UI.Tests;

public class MainWindowTests
{
    private static T Find<T>(Control root, string name) where T : Control =>
        root.GetLogicalDescendants().OfType<T>().FirstOrDefault(c => c.Name == name)
        ?? throw new InvalidOperationException($"{typeof(T).Name} '{name}' not found");

    private static void Pump()
    {
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public void The_sidebar_holds_only_the_imports_under_Files()
    {
        var host = new TestHost();
        host.Window.Show();
        Dispatcher.UIThread.RunJobs();
        double Y(Avalonia.Visual v) => v.TranslatePoint(default, host.Window)!.Value.Y;
        // Decision R1-1: imports on top; the search box is in the Files window, so there is no Search item any more.
        // Requests 7: Toolbar and Watch folders are buttons of the Files window, Name alerts is in its Toolbar
        double[] order = [Y(host.SidebarTool("Import files...")), Y(host.SidebarTool("Import folder...")), Y(host.SidebarTool("Import path..."))];
        string[] gone = ["Search", "Toolbar", "Name alerts", "Watch folders"];
        Assert.DoesNotContain(host.Window.GetVisualDescendants().OfType<Button>(),
            b => b.Classes.Contains("navSub") && gone.Contains(b.GetValue(Avalonia.Automation.AutomationProperties.NameProperty) ?? ""));

        Assert.Equal(order.Order(), order);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_Toolbar_and_Name_alerts_buttons_are_pressed_while_on_and_work_the_same_with_the_sidebar_closed(bool closed)
    {
        var host = new TestHost();
        host.Window.Show();
        if (closed)
        {
            host.ViewModel.ToggleSidebarCommand.Execute(null);
        }

        Dispatcher.UIThread.RunJobs();
        var files = host.ViewModel.Files;
        Avalonia.Controls.Primitives.ToggleButton Toggle(string name) =>
            host.Window.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.ToggleButton>().First(t => t.Name == name);
        var toolbar = Toggle("FunctionsToolbarToggle");
        var alerts = Toggle("NameAlertsToggle");

        Assert.True(toolbar.IsChecked);
        Assert.True(alerts.IsChecked);
        Assert.True(toolbar.IsEffectivelyVisible && alerts.IsEffectivelyVisible);

        alerts.Command!.Execute(null);
        toolbar.Command!.Execute(null);
        Dispatcher.UIThread.RunJobs();

        Assert.False(files.ShowFunctionsToolbar);
        Assert.False(files.AlertsEnabled);
        Assert.False(toolbar.IsChecked);
        Assert.False(alerts.IsChecked);
        Assert.True(toolbar.IsEffectivelyVisible);
        Assert.False(host.Settings.Current.FilenameAlerts.Enabled);
        Assert.True(host.Settings.Current.Ui.HideFunctionsToolbar);
    }

    [AvaloniaFact]
    public void Main_window_opens_on_the_files_page_with_the_sidebar()
    {
        var host = new TestHost();
        host.Window.Show();
        Pump();

        Assert.Equal("Seek and Decode", host.Window.Title);
        Assert.IsType<FilesPageViewModel>(host.ViewModel.CurrentPage);
        Assert.Equal(["Files and Conversion", "Pixelmap Builder", "Slideshow Builder", "Cutter", "Timecoder"], host.ViewModel.TopItems.Select(i => i.Title));
        Assert.Equal(["Settings", "Guide", "Bug Report", "Diagnostics"], host.ViewModel.BottomItems.Select(i => i.Title));
        Assert.Equal(9, host.Window.GetVisualDescendants().OfType<RadioButton>().Count(r => r.Classes.Contains("nav")));
        Assert.True(host.Window.MinWidth >= 900 && host.Window.MinHeight >= 560);
        host.Window.Close();
    }

    [AvaloniaFact]
    public void Keyboard_shortcuts_use_digits_only()
    {
        var host = new TestHost();
        host.Window.Show();
        Pump();

        host.Window.KeyPressQwerty(PhysicalKey.Digit2, RawInputModifiers.Control);
        Pump();
        Assert.IsType<MapBuilderPageViewModel>(host.ViewModel.CurrentPage);

        var expanded = host.ViewModel.Files.IsConversionPanelExpanded;
        host.Window.KeyPressQwerty(PhysicalKey.Digit3, RawInputModifiers.Control);
        Pump();
        Assert.IsType<FilesPageViewModel>(host.ViewModel.CurrentPage);
        Assert.NotEqual(expanded, host.ViewModel.Files.IsConversionPanelExpanded);

        host.ViewModel.NavigateCommand.Execute(host.ViewModel.Settings);
        host.Window.KeyPressQwerty(PhysicalKey.Digit1, RawInputModifiers.Control);
        Pump();
        Assert.IsType<FilesPageViewModel>(host.ViewModel.CurrentPage);
        host.Window.Close();
    }

    [AvaloniaFact]
    public void View_menu_shows_the_shortcuts_as_typed()
    {
        var host = new TestHost();
        host.Window.Show();
        Pump();

        var view = host.Window.GetLogicalDescendants().OfType<MenuItem>().Single(m => Equals(m.Header, "_View"));
        view.Open();
        Pump();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();

        string GestureText(string header)
        {
            var item = view.GetLogicalDescendants().OfType<MenuItem>().Single(m => Equals(m.Header, header));
            return item.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "PART_InputGestureText").Text ?? string.Empty;
        }

        Assert.Equal("Ctrl+1", GestureText("_Files and Conversion"));
        Assert.Equal("Ctrl+2", GestureText("_Pixelmap Builder"));
        Assert.Equal("Ctrl+3", GestureText("_Render Queue panel"));
        host.Window.Close();
    }

    [AvaloniaFact]
    public void Clicking_a_sidebar_item_switches_the_page()
    {
        var host = new TestHost();
        host.Window.Show();
        Pump();

        var mapBuilderButton = host.Window.GetVisualDescendants().OfType<RadioButton>()
            .Single(r => r.Classes.Contains("nav") && Equals(r.GetValue(Avalonia.Automation.AutomationProperties.NameProperty), "Pixelmap Builder"));
        mapBuilderButton.IsChecked = true;
        Pump();

        Assert.IsType<MapBuilderPageViewModel>(host.ViewModel.CurrentPage);
        Assert.Single(host.Window.GetVisualDescendants().OfType<MapBuilderPageView>());
        Assert.False(host.ViewModel.TopItems[0].IsSelected);
        host.Window.Close();
    }

    [AvaloniaFact]
    public void Sidebar_sub_items_show_only_under_the_selected_item()
    {
        var host = new TestHost();
        host.Window.Width = 1600;
        host.Window.Height = 900;
        host.Window.Show();
        Pump();

        Button Sub(string title) => host.Window.GetVisualDescendants().OfType<Button>()
            .Single(b => b.Classes.Contains("navSub") && Equals(b.GetValue(Avalonia.Automation.AutomationProperties.NameProperty), title));
        bool Shown(string title) => host.Window.GetVisualDescendants().OfType<Button>()
            .Any(b => b.Classes.Contains("navSub") && b.IsEffectivelyVisible && Equals(b.GetValue(Avalonia.Automation.AutomationProperties.NameProperty), title));
        string[] imports = ["Import files...", "Import folder...", "Import path..."];
        string[] tools = ["Display", "Screen"];

        // Files and Conversion selected: the imports are under it, the toolbar has no import buttons any more
        Assert.All(imports, t => Assert.True(Shown(t), t));
        Assert.All(tools, t => Assert.False(Shown(t), t));
        var filesView = host.Window.GetVisualDescendants().OfType<FilesPageView>().Single();
        Assert.DoesNotContain(filesView.GetLogicalDescendants().OfType<Button>(), b => b.Name is "ImportFilesButton" or "ImportFolderButton" or "ImportPathButton");
        var filesNav = host.Window.GetVisualDescendants().OfType<RadioButton>()
            .Single(r => r.Classes.Contains("nav") && Equals(r.GetValue(Avalonia.Automation.AutomationProperties.NameProperty), "Files and Conversion"));
        var pixelNav = host.Window.GetVisualDescendants().OfType<RadioButton>()
            .Single(r => r.Classes.Contains("nav") && Equals(r.GetValue(Avalonia.Automation.AutomationProperties.NameProperty), "Pixelmap Builder"));
        Assert.True(Sub("Import files...").TranslatePoint(default, host.Window)!.Value.Y > filesNav.TranslatePoint(default, host.Window)!.Value.Y);
        Assert.True(Sub("Import path...").TranslatePoint(default, host.Window)!.Value.Y < pixelNav.TranslatePoint(default, host.Window)!.Value.Y,
            "the imports sit between Files and Conversion and Pixelmap Builder");

        Sub("Import path...").Command!.Execute(null);
        Pump();
        Assert.True(host.ViewModel.Files.IsImportPathVisible);
        host.ViewModel.Files.CancelImportPathCommand.Execute(null);

        // Pixelmap Builder selected: its two tools replace the imports; the active one is marked, a click switches and is remembered
        pixelNav.IsChecked = true;
        Pump();
        Assert.IsType<MapBuilderPageViewModel>(host.ViewModel.CurrentPage);
        Assert.All(imports, t => Assert.False(Shown(t), t));
        Assert.All(tools, t => Assert.True(Shown(t), t));
        Assert.Contains("active", Sub("Display").Classes);
        Assert.DoesNotContain("active", Sub("Screen").Classes);
        var view = host.Window.GetVisualDescendants().OfType<MapBuilderPageView>().Single();
        Assert.Empty(view.GetVisualDescendants().OfType<RadioButton>()); // no tab strip on the page

        host.Window.CaptureRenderedFrame()?.Dispose();
        var screen = Sub("Screen");
        var centre = screen.TranslatePoint(new Point(screen.Bounds.Width / 2, screen.Bounds.Height / 2), host.Window)!.Value;
        host.Window.MouseDown(centre, MouseButton.Left);
        host.Window.MouseUp(centre, MouseButton.Left);
        Pump();

        Assert.Equal("Screen Builder", Find<TextBlock>(view, "ToolTitleText").Text);
        Assert.Contains("active", Sub("Screen").Classes);
        Assert.DoesNotContain("active", Sub("Display").Classes);
        Assert.Equal(MapBuilderTab.Screen, host.Settings.Current.MapBuilder.LastTab);
        host.Settings.FlushAsync().Wait(TestContext.Current.CancellationToken);
        Assert.Contains("\"lastTab\": \"Screen\"", host.FileSystem.Read(TestHost.Location.SettingsFile), StringComparison.Ordinal);

        // Icon rail: the sub-items keep only their icon, centred under the item icon, and stay inside the rail
        host.ViewModel.ToggleSidebarCommand.Execute(null);
        Pump();
        var sidebar = Find<Border>(host.Window, "Sidebar");
        foreach (var t in tools)
        {
            var sub = Sub(t);
            Assert.False(sub.GetVisualDescendants().OfType<TextBlock>().Single(b => b.Classes.Contains("navSubTitle")).IsEffectivelyVisible, t);
            var icon = sub.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().Single(p => p.IsEffectivelyVisible);
            var navIcon = pixelNav.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().Single();
            var iconCentre = icon.TranslatePoint(new Point(icon.Bounds.Width / 2, 0), host.Window)!.Value.X;
            var navCentre = navIcon.TranslatePoint(new Point(navIcon.Bounds.Width / 2, 0), host.Window)!.Value.X;
            Assert.Equal(navCentre, iconCentre, 1.0);
            Assert.True(sub.TranslatePoint(new Point(sub.Bounds.Width, 0), host.Window)!.Value.X <= sidebar.Bounds.Width, t);
        }

        host.Window.Close();
    }

    [AvaloniaFact]
    public void Conversion_panel_header_is_always_visible_and_toggle_is_remembered()
    {
        var host = new TestHost();
        host.Window.Show();
        Pump();
        var files = host.Window.GetVisualDescendants().OfType<FilesPageView>().Single();
        var header = Find<Border>(files, "ConversionHeader");
        var body = Find<Border>(files, "ConversionBody");
        var toggle = Find<Button>(files, "ConversionToggleButton");
        Assert.True(header.IsEffectivelyVisible);
        Assert.False(body.IsEffectivelyVisible);
        var closedPosition = toggle.TranslatePoint(default, host.Window);

        host.ViewModel.ToggleConversionPanelCommand.Execute(null);
        Pump();

        // The Show/Hide button never moves when the panel opens or closes.
        Assert.Equal(closedPosition, toggle.TranslatePoint(default, host.Window));
        Assert.True(body.Bounds.Bottom <= header.Bounds.Top + 0.5, "the panel opens above the header bar");
        Assert.True(header.IsEffectivelyVisible);
        Assert.True(body.IsEffectivelyVisible);
        Assert.True(host.Settings.Current.Ui.ConversionPanelExpanded);
        host.Window.Close();
    }

    [AvaloniaFact]
    public void Exception_on_the_ui_thread_is_logged_and_shown_and_the_app_survives()
    {
        var host = new TestHost();
        host.Window.Show();
        Pump();
        using var handler = new GlobalExceptionHandler(host.Log);
        handler.AttachPresenter(host.ViewModel);
        handler.Install(Dispatcher.UIThread, includeProcessWideHandlers: false);

        Dispatcher.UIThread.Post(() => throw new InvalidOperationException("Test exception thrown on purpose"));
        Pump();

        Assert.Contains(host.Log.Entries, e => e.Level == LogLevel.Error && e.Exception?.Message == "Test exception thrown on purpose");
        Assert.True(host.ViewModel.IsErrorVisible);
        Assert.True(Find<Border>(host.Window, "ErrorOverlay").IsEffectivelyVisible);
        Assert.Contains("Test exception thrown on purpose", Find<TextBlock>(host.Window, "ErrorMessageText").Text, StringComparison.Ordinal);

        // Still alive and usable
        Find<Button>(host.Window, "DismissErrorButton").Command!.Execute(null);
        host.ViewModel.NavigateCommand.Execute(host.ViewModel.Settings);
        Pump();
        Assert.True(host.Window.IsVisible);
        Assert.False(host.ViewModel.IsErrorVisible);
        Assert.IsType<SettingsPageViewModel>(host.ViewModel.CurrentPage);
        host.Window.Close();
    }

    [AvaloniaFact]
    public void Error_storm_shows_one_overlay_with_a_counter()
    {
        var host = new TestHost();
        host.ViewModel.ShowError("Something went wrong", "first");
        host.ViewModel.ShowError("Something went wrong", "second");
        host.ViewModel.ShowError("Something went wrong", "third");

        Assert.Contains("2 more error(s)", host.ViewModel.ErrorMessage, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public void Reset_to_defaults_asks_first_then_restores_defaults()
    {
        var host = new TestHost();
        host.Settings.Update(s => s with { Ui = s.Ui with { ConversionPanelHeight = 500 } });
        var page = host.ViewModel.Settings;

        page.AskResetCommand.Execute(null);
        Assert.True(page.IsConfirmingReset);
        Assert.Equal(500, host.Settings.Current.Ui.ConversionPanelHeight);

        page.ConfirmResetCommand.Execute(null);
        host.Settings.FlushAsync().Wait(TestContext.Current.CancellationToken);

        Assert.Equal(AppSettings.Defaults, host.Settings.Current);
        Assert.Equal(new UiSettings().ConversionPanelHeight, host.ViewModel.Files.ConversionPanelHeight);
        Assert.Equal(AppSettings.Defaults, SettingsCodec.Decode(host.FileSystem.Read(TestHost.Location.SettingsFile)).Settings);
        Assert.NotNull(page.StatusMessage);
    }

    [AvaloniaFact]
    public void Ffmpeg_blocked_by_Windows_Security_opens_the_error_window_once_and_the_status_bar_explains_it()
    {
        // User bug 2026-11-15 (decision R3-1): nothing said why ffmpeg did not work
        var blocked = SeekAndDecode.Infrastructure.Processes.BlockedStart.Describe(new System.ComponentModel.Win32Exception(225), @"C:\bin\ffmpeg.exe");
        var problem = new ToolsState(ToolsPhase.Problem, TestHost.ReadyTools.Preparation,
            new Infrastructure.Tools.SelfCheckReport(null, "9.0.2", false, false, true, [$"ffmpeg did not report a version (could not start: {blocked})."]));
        var host = new TestHost(problem);
        host.Window.Show();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("ffmpeg blocked by Windows Security: point here for the details", host.ViewModel.ToolsStatus);
        Assert.Contains("Protection history", host.ViewModel.ToolsStatusTip, StringComparison.Ordinal);
        var status = host.Window.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "ToolsStatusText");
        Assert.Equal(host.ViewModel.ToolsStatusTip, ToolTip.GetTip(status));
        Assert.Equal(PlacementMode.Top, ToolTip.GetPlacement(status));
        Assert.True(host.ViewModel.IsErrorVisible);
        Assert.Equal("ffmpeg cannot start", host.ViewModel.ErrorTitle);
        Assert.Contains("reported a threat", host.ViewModel.ErrorMessage, StringComparison.Ordinal);

        // The same problem again (Run self-check again) does not open the window a second time
        host.ViewModel.DismissErrorCommand.Execute(null);
        host.Tools.Set(problem);
        Dispatcher.UIThread.RunJobs();
        Assert.False(host.ViewModel.IsErrorVisible);

        host.Tools.Set(TestHost.ReadyTools);
        Dispatcher.UIThread.RunJobs();
        Assert.Null(host.ViewModel.ToolsStatusTip);
    }

    [AvaloniaFact]
    public void Diagnostics_show_self_check_results_and_problems()
    {
        var host = new TestHost(new ToolsState(ToolsPhase.Problem,
            TestHost.ReadyTools.Preparation,
            new Infrastructure.Tools.SelfCheckReport("9.0.2", "9.0.2", true, false, true, ["The ffmpeg 'hap' encoder has no snappy compressor (needed for chunks)."])));

        var diagnostics = host.ViewModel.Diagnostics;

        Assert.True(diagnostics.HasProblems);
        Assert.Contains(diagnostics.Rows, r => r.Label == "Snappy (HAP chunks)" && r.IsError);
        Assert.Contains(diagnostics.Rows, r => r.Label == "HAP encoder" && r.IsOk);
        Assert.Equal("ffmpeg problem: point here, or see Help > Diagnostics", host.ViewModel.ToolsStatus);
        Assert.Equal("The ffmpeg 'hap' encoder has no snappy compressor (needed for chunks).", host.ViewModel.ToolsStatusTip);
        Assert.False(host.ViewModel.IsErrorVisible);

        diagnostics.RunSelfCheckCommand.Execute(null);
        Assert.Equal(1, host.Tools.RefreshCount);

        diagnostics.OpenLogsFolderCommand.Execute(null);
        Assert.Equal([TestHost.Location.LogsFolder], host.Shell.OpenedFolders);
    }

    [AvaloniaFact]
    public void The_top_edge_of_the_Render_Queue_is_in_the_theme_colour_open_or_closed()
    {
        var host = new TestHost();
        host.Window.Show();
        Pump();
        var accent = (Avalonia.Media.ISolidColorBrush)Application.Current!.FindResource("SadAccentBrush")!;
        var files = host.ViewModel.Files;
        var header = host.Window.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "ConversionHeader");
        var handle = host.Window.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "SplitterHandle");

        if (files.IsConversionPanelExpanded)
        {
            files.ToggleConversionPanelCommand.Execute(null);
            Pump();
        }

        Assert.Equal(accent.Color, ((Avalonia.Media.ISolidColorBrush)header.BorderBrush!).Color);
        Assert.Equal(2, header.BorderThickness.Top);

        files.ToggleConversionPanelCommand.Execute(null);
        Pump();
        Assert.True(handle.IsEffectivelyVisible);
        Assert.Equal(accent.Color, ((Avalonia.Media.ISolidColorBrush)handle.Background!).Color);
        Assert.NotEqual(accent.Color, ((Avalonia.Media.ISolidColorBrush)header.BorderBrush!).Color); // open: only the handle on top is coloured
        host.Window.Close();
    }
}
