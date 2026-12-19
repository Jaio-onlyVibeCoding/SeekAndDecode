using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SeekAndDecode.App.ViewModels;
using SeekAndDecode.Core.BugReports;
using SeekAndDecode.Core.Help;

namespace SeekAndDecode.UI.Tests;

/// <summary>Guide and Bug Report pages (spec/20).</summary>
public class HelpPagesTests
{
    private static TestHost Open()
    {
        var host = new TestHost();
        host.Window.Show();
        Dispatcher.UIThread.RunJobs();
        return host;
    }

    private static T Find<T>(TestHost host, string name)
        where T : Control =>
        host.Window.GetVisualDescendants().OfType<T>().First(c => c.Name == name);

    [AvaloniaFact]
    public void F1_opens_the_guide_and_a_chapter_opens_its_parts_under_it()
    {
        var host = Open();
        host.Window.KeyPressQwerty(PhysicalKey.F1, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.Same(host.ViewModel.Guide, host.ViewModel.CurrentPage);

        // The chapters only, Getting started shown with its overview
        var guide = host.ViewModel.Guide;
        var menu = Find<ListBox>(host, "GuideMenu");
        Assert.Equal(GuideContent.Chapters.Select(c => c.Title), guide.MenuItems.Select(i => i.Title));
        Assert.Equal("Getting started", Find<TextBlock>(host, "GuideSectionTitle").Text);
        Assert.True(Find<TextBlock>(host, "GuideOverview").IsVisible);

        // A chapter: its overview, and its parts open under it in the menu
        guide.SelectedItem = guide.MenuItems.Single(i => i.Title == "Files and Conversion");
        Dispatcher.UIThread.RunJobs();
        var files = GuideContent.Chapters.Single(c => c.Title == "Files and Conversion");
        Assert.Equal(GuideContent.Chapters.Count + files.Parts.Count, menu.ItemCount);
        Assert.Equal(files.Parts[0].Title, guide.MenuItems[2].Title);
        Assert.True(guide.MenuItems[2].IsPart);
        Assert.Same(guide.MenuItems[1], menu.SelectedItem);
        Assert.Equal(files.Overview, Find<TextBlock>(host, "GuideOverview").Text);
        Assert.Equal(files.Parts.Select(p => p.Title), guide.ChapterParts.Select(p => p.Title)); // the parts listed under the overview too
        Assert.True(Find<StackPanel>(host, "GuideChapterParts").IsVisible);
        guide.OpenPartCommand.Execute(guide.ChapterParts.Single(p => p.Title == "Watch folders"));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Watch folders", Find<TextBlock>(host, "GuideSectionTitle").Text);
        Assert.False(Find<StackPanel>(host, "GuideChapterParts").IsVisible);
        Assert.Equal("Watch folders", (menu.SelectedItem as GuideMenuItem)?.Title);

        // A part shows only that part
        guide.SelectedItem = guide.MenuItems.Single(i => i.Title == "Renaming files");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Renaming files", Find<TextBlock>(host, "GuideSectionTitle").Text);
        Assert.False(Find<TextBlock>(host, "GuideOverview").IsVisible);
        Assert.Contains(Find<ItemsControl>(host, "GuideTopics").Items.OfType<GuideTopic>(), t => t.Keys == "Enter");
        Assert.Equal(GuideContent.Chapters.Count + files.Parts.Count, menu.ItemCount);

        // Another chapter closes the parts of the first one
        guide.SelectedItem = guide.MenuItems.Single(i => i.Title == "Help");
        Dispatcher.UIThread.RunJobs();
        var help = GuideContent.Chapters.Single(c => c.Title == "Help");
        Assert.Equal(GuideContent.Chapters.Count + help.Parts.Count, menu.ItemCount);
        Assert.DoesNotContain(guide.MenuItems, i => i.Title == "Renaming files");
        Assert.Equal(GuidePageViewModel.ShortcutsTitle, guide.MenuItems[^1].Title);
        host.Window.Close();
    }

    [AvaloniaFact]
    public void Guide_search_lists_the_pages_with_matches_and_clearing_it_goes_back()
    {
        var host = Open();
        host.ViewModel.NavigateCommand.Execute(host.ViewModel.Guide);
        Dispatcher.UIThread.RunJobs();
        var guide = host.ViewModel.Guide;
        guide.Open("Renaming files");
        Dispatcher.UIThread.RunJobs();
        var box = Find<TextBox>(host, "GuideSearchBox");
        box.Focus();
        host.Window.KeyTextInput("filter");
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("filter", guide.SearchText);
        Assert.NotEmpty(guide.MenuItems);
        Assert.All(guide.MenuItems, i => Assert.False(i.IsPart));
        Assert.NotNull(guide.SelectedItem);
        Assert.EndsWith("found", Find<TextBlock>(host, "GuideResultText").Text, StringComparison.Ordinal);

        guide.SearchText = "xyzzy";
        Dispatcher.UIThread.RunJobs();
        Assert.True(guide.HasNoResults);
        Assert.Null(guide.SelectedItem);
        Assert.StartsWith("No topic matches", guide.SearchResultText, StringComparison.Ordinal);

        // Back to the page that was open before the search
        guide.SearchText = "";
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Renaming files", guide.SelectedItem?.Title);
        Assert.Equal("Renaming files", Find<TextBlock>(host, "GuideSectionTitle").Text);
        Assert.Contains(guide.MenuItems, i => i.Title == "Files and Conversion");
        host.Window.Close();
    }

    [AvaloniaFact]
    public void Every_menu_shortcut_is_explained_in_the_guide()
    {
        var host = Open();
        var guideKeys = GuideContent.Shortcuts.SelectMany(t => t.Keys.Split(" / ")).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var gestures = host.Window.GetLogicalDescendants().OfType<Menu>().Single().Items.OfType<MenuItem>()
            .SelectMany(m => m.Items.OfType<MenuItem>())
            .Where(m => m.IsVisible) // a hidden entry (View > Minigame panel while no game exists, M6-12) shows no shortcut
            .Select(m => m.InputGesture)
            .Where(g => g is not null && g.Key != Key.F4) // Alt+F4 is Windows itself
            .Select(g => System.Text.RegularExpressions.Regex.Replace(g!.ToString(), @"\bD(\d)\b", "$1").Replace("Return", "Enter", StringComparison.Ordinal))
            .ToList();

        Assert.Contains("F1", gestures);
        Assert.All(gestures, g => Assert.Contains(g, guideKeys));
        host.Window.Close();
    }

    [AvaloniaFact]
    public void Help_menu_opens_both_pages()
    {
        var host = Open();
        var help = host.Window.GetLogicalDescendants().OfType<MenuItem>().Single(m => Equals(m.Header, "_Help"));
        var items = help.Items.OfType<MenuItem>().Where(m => m.Name is not null).ToDictionary(m => m.Name!);

        items["BugReportMenuItem"].Command!.Execute(items["BugReportMenuItem"].CommandParameter);
        Assert.Same(host.ViewModel.BugReport, host.ViewModel.CurrentPage);
        items["GuideMenuItem"].Command!.Execute(items["GuideMenuItem"].CommandParameter);
        Assert.Same(host.ViewModel.Guide, host.ViewModel.CurrentPage);
        host.Window.Close();
    }

    [AvaloniaFact]
    public void Bug_report_says_what_is_missing_and_saves_nothing_until_complete()
    {
        var host = Open();
        host.ViewModel.NavigateCommand.Execute(host.ViewModel.BugReport);
        Dispatcher.UIThread.RunJobs();
        var report = host.ViewModel.BugReport;

        Find<Button>(host, "BugSaveButton").Command!.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Empty(host.BugReports.Saved);
        var missing = Find<TextBlock>(host, "BugValidationText");
        Assert.True(missing.IsEffectivelyVisible);
        Assert.Contains("title", missing.Text, StringComparison.Ordinal);
        Assert.Contains("steps", missing.Text, StringComparison.Ordinal);
        Assert.NotEmpty(Find<ItemsControl>(host, "BugTips").Items);
        Assert.Equal(BugArea.Other, report.SelectedArea.Value);
        host.Window.Close();
    }

    [AvaloniaFact]
    public void Bug_report_is_saved_with_the_form_the_environment_and_the_log()
    {
        var host = Open();
        host.Lister.File(@"D:\M\a.mp4");
        host.Lister.File(@"D:\M\b.mp4");
        host.Import(@"D:\M");
        host.ViewModel.Files.CheckAllCommand.Execute(null);
        host.ViewModel.NavigateCommand.Execute(host.ViewModel.BugReport);
        Dispatcher.UIThread.RunJobs();

        var report = host.ViewModel.BugReport;
        report.ReportTitle = "Rename skips files";
        report.SelectedArea = BugReportPageViewModel.AreaChoices.Single(c => c.Value == BugArea.Renaming);
        report.Steps = "1. Import\n2. Rename";
        report.Actual = "Nothing renamed";
        report.SaveCommand.Execute(null);
        TestHost.RunUntil(() => !report.IsSaving && host.BugReports.Saved.Count == 1);
        Dispatcher.UIThread.RunJobs();

        var (path, text) = host.BugReports.Saved.Single();
        Assert.StartsWith(@"C:\Data\bug-reports\bug-", path, StringComparison.Ordinal);
        Assert.EndsWith("-rename-skips-files.md", path, StringComparison.Ordinal);
        Assert.StartsWith(BugReportFormatter.Marker, text, StringComparison.Ordinal);
        Assert.Contains("- Where: Renaming", text, StringComparison.Ordinal);
        Assert.Contains("- Page when reporting: Files and Conversion", text, StringComparison.Ordinal);
        Assert.Contains("- Files in the list: 2 (2 checked)", text, StringComparison.Ordinal);
        Assert.Contains("Not renamed: a -> b", text, StringComparison.Ordinal); // log tail
        Assert.DoesNotContain("pw", text.Split('\n').Where(l => l.StartsWith("- Settings", StringComparison.Ordinal)).Single(), StringComparison.Ordinal);
        Assert.Contains(path, Find<TextBlock>(host, "BugSavedText").Text, StringComparison.Ordinal);
        Assert.Contains(host.Log.Entries, e => e.Message.Contains("Bug report saved", StringComparison.Ordinal));

        report.IncludeLog = false;
        report.SaveCommand.Execute(null);
        TestHost.RunUntil(() => !report.IsSaving && host.BugReports.Saved.Count == 2);
        Assert.Contains(host.BugReports.Saved.Values, t => t.Contains("Not included", StringComparison.Ordinal));

        Find<Button>(host, "BugOpenFolderButton").Command!.Execute(null);
        Assert.Equal(1, host.BugReports.EnsureFolderCalls);
        Assert.Contains(@"C:\Data\bug-reports", host.Shell.OpenedFolders);

        report.NewReportCommand.Execute(null);
        Assert.Equal("", report.ReportTitle);
        Assert.Equal("", report.SavedText);
        host.Window.Close();
    }

    [AvaloniaFact]
    public async Task Bug_report_shows_the_developer_address_and_copies_it()
    {
        var host = Open();
        host.ViewModel.NavigateCommand.Execute(host.ViewModel.BugReport);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("jacopotavianucci@gmail.com", Find<SelectableTextBlock>(host, "BugEmailText").Text);
        Assert.DoesNotContain(host.Window.GetVisualDescendants().OfType<Button>(), b => b.Name == "BugWriteEmailButton"); // no email program
        Find<Button>(host, "BugCopyAddressButton").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        TestHost.RunUntil(() => host.ViewModel.BugReport.AddressNotice.Length > 0);

        Assert.Equal("Address copied to the clipboard.", host.ViewModel.BugReport.AddressNotice);
        Assert.Equal("jacopotavianucci@gmail.com", await host.Window.Clipboard!.TryGetTextAsync());
        Assert.Empty(host.Shell.OpenedLinks);
        Assert.Empty(host.BugReports.Saved); // nothing is saved or sent by itself
        host.Window.Close();
    }

    [AvaloniaFact]
    public async Task About_shows_the_credits_opens_linkedin_and_copies_the_email()
    {
        var host = Open();
        host.ViewModel.ShowAboutCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("Created by Jacopo Tavianucci.", Find<TextBlock>(host, "CreditsText").Text);
        Assert.Contains("Claude Code", Find<TextBlock>(host, "BuiltWithText").Text, StringComparison.Ordinal);
        Assert.Equal("jacopotavianucci@gmail.com", Find<Button>(host, "AuthorEmailButton").Content);

        Find<Button>(host, "AuthorLinkedInButton").Command!.Execute(null);
        Find<Button>(host, "AuthorEmailButton").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        TestHost.RunUntil(() => host.ViewModel.AboutNotice.Length > 0);

        Assert.Equal(["https://www.linkedin.com/in/jacopo-tavianucci-767b16179/"], host.Shell.OpenedLinks); // the email opens nothing
        Assert.Equal("jacopotavianucci@gmail.com", await host.Window.Clipboard!.TryGetTextAsync());
        Assert.Equal("Email address copied to the clipboard.", host.ViewModel.AboutNotice);
        host.ViewModel.CloseAboutCommand.Execute(null);
        Assert.Equal("", host.ViewModel.AboutNotice);
        host.Window.Close();
    }

    [AvaloniaFact]
    public void About_shows_the_version_the_license_the_source_and_each_license_text()
    {
        var host = Open();
        host.ViewModel.ShowAboutCommand.Execute(null);
        TestHost.RunUntil(() => host.ViewModel.LicenseText.Length > 0);

        Assert.StartsWith($"Seek and Decode {SeekAndDecode.App.Services.AppInfo.Version}\n", Find<TextBlock>(host, "AboutVersionText").Text, StringComparison.Ordinal);
        Assert.Matches(@"^\d+\.\d+\.\d+$", SeekAndDecode.App.Services.AppInfo.Version); // SemVer, no commit hash
        Assert.Equal("Seek and Decode", host.Window.Title);
        Assert.NotNull(host.Window.Icon);
        var license = Find<TextBlock>(host, "AppLicenseText").Text!;
        Assert.Contains("GNU General Public License, version 3", license, StringComparison.Ordinal);
        Assert.Contains("Source code:", license, StringComparison.Ordinal);

        Assert.Contains("GNU GENERAL PUBLIC LICENSE", host.ViewModel.LicenseText, StringComparison.Ordinal);
        host.ViewModel.SelectedLicense = MainWindowViewModel.LibrariesLicenseChoice;
        TestHost.RunUntil(() => host.ViewModel.LicenseText.Contains("Avalonia", StringComparison.Ordinal));
        host.ViewModel.SelectedLicense = MainWindowViewModel.ToolsLicenseChoice;
        TestHost.RunUntil(() => host.ViewModel.LicenseText.Contains("FFmpeg", StringComparison.Ordinal));
        Assert.Equal(3, Find<ComboBox>(host, "LicenseChoiceBox").ItemCount);
        host.Window.Close();
    }
}
