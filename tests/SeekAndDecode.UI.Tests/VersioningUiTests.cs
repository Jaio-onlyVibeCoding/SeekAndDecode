using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SeekAndDecode.App.ViewModels;
using SeekAndDecode.Core.Settings;

namespace SeekAndDecode.UI.Tests;

/// <summary>Toolbar row "Versioning" and Settings > Versioning (spec/30, decisions R2-8, R5-2).</summary>
public class VersioningUiTests
{
    [AvaloniaFact]
    public void The_button_checks_the_older_versions_unchecks_the_highest_and_says_what_it_did()
    {
        var host = new TestHost();
        host.Window.Show();
        var files = host.ViewModel.Files;
        var button = host.Window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "VersioningButton");
        Assert.Equal("Versioning", Avalonia.Automation.AutomationProperties.GetName(button)); // icon only (decision M6-7)
        Assert.False(button.IsEffectivelyEnabled); // empty list

        host.Lister.File(@"D:\M\shot_V1.mov").File(@"D:\M\shot_v02.mp4").File(@"D:\M\shot_V003.mov").File(@"D:\M\logo.png");
        host.Import(@"D:\M");
        host.SettleAnalysis();
        files.ShowFunctionsToolbar = true;
        Dispatcher.UIThread.RunJobs();
        files.List.SetChecked(files.List.FindFile(@"D:\M\shot_V003.mov")!, true);
        Dispatcher.UIThread.RunJobs();
        Assert.True(button.IsEffectivelyEnabled);
        Assert.True(button.IsEffectivelyVisible);

        button.Command!.Execute(null);
        Dispatcher.UIThread.RunJobs();

        // Another extension is still a version of the same file (decision R5-2)
        Assert.Equal(["shot_V1.mov", "shot_v02.mp4"], files.Rows.Where(r => r.IsFile && r.IsChecked == true).Select(r => r.Name).Order(StringComparer.Ordinal));
        Assert.Equal(NoticeKind.Success, files.Notice.Kind);
        Assert.Contains("2 older versions of 1 file checked", files.Notice.Text, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public void Without_versions_a_message_says_none_was_found_and_nothing_changes()
    {
        var host = new TestHost();
        host.Window.Show();
        host.Lister.File(@"D:\M\a.mov").File(@"D:\M\b_V1.mov");
        host.Import(@"D:\M");
        host.SettleAnalysis();
        var files = host.ViewModel.Files;

        files.CheckVersionsCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();

        Assert.DoesNotContain(files.Rows, r => r.IsChecked == true);
        Assert.Equal(NoticeKind.Info, files.Notice.Kind);
        Assert.StartsWith("No versions", files.Notice.Text, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public void The_settings_section_changes_the_suffixes_and_what_the_button_checks_and_is_saved()
    {
        var host = new TestHost();
        host.Window.Show();
        host.Lister.File(@"D:\M\clip-ver1_final.mov").File(@"D:\M\clip-ver2_final.mov").File(@"D:\M\clip-ver3_final.mxf").File(@"D:\M\clip_v1.mov").File(@"D:\M\clip_v2.mov");
        host.Import(@"D:\M");
        host.SettleAnalysis();
        var files = host.ViewModel.Files;
        var section = host.ViewModel.Settings.Versioning;
        Assert.Equal("_v", section.SuffixBegin);
        Assert.Equal("Version 2 of \"clip\"", section.TryResult);
        Assert.Contains("check the older versions", files.VersioningTip, StringComparison.Ordinal);

        section.SuffixBegin = "-ver";
        Assert.Equal(["_frame<n>"], section.SuffixEnds.Select(e => e.Text));
        section.SuffixEnds[0].Text = "_final";
        section.AddSuffixEndCommand.Execute(null);
        section.SuffixEnds[1].Text = "_take<n>";
        section.AddSuffixEndCommand.Execute(null); // an empty box is not saved
        section.SeparateExtensions = "WAV aif";
        section.AcrossFolders = true;
        section.SelectedCheck = VersioningViewModel.CheckChoices.Single(c => c.Value == VersioningCheck.Latest);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(
            new VersioningSettings { SuffixBegin = "-ver", SuffixEnds = ["_final", "_take<n>"], SeparateExtensions = "wav, aif", AcrossFolders = true, Check = VersioningCheck.Latest },
            host.Settings.Current.Versioning);
        Assert.Contains("check the latest version", files.VersioningTip, StringComparison.Ordinal);
        Assert.Contains("name-ver01", files.VersioningTip, StringComparison.Ordinal);
        Assert.Equal("No -ver<number> tag at the end: version 0 of \"clip_v002\"", section.TryResult);
        section.TryName = "clip-ver7_take12.mov";
        Assert.Equal("Version 7 of \"clip\"", section.TryResult);
        section.SuffixEnds[2].RemoveCommand.Execute(null);
        section.SuffixEnds[1].RemoveCommand.Execute(null);
        Assert.Equal(["_final"], host.Settings.Current.Versioning.SuffixEnds);
        Assert.StartsWith("No -ver", section.TryResult, StringComparison.Ordinal);

        files.CheckVersionsCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(["clip-ver3_final.mxf"], files.Rows.Where(r => r.IsFile && r.IsChecked == true).Select(r => r.Name));
        Assert.Contains("1 latest version of 1 file checked", files.Notice.Text, StringComparison.Ordinal);

        // Empty suffix begin: off, and the button says so
        section.SuffixBegin = "";
        Dispatcher.UIThread.RunJobs();
        files.CheckVersionsCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.StartsWith("Versioning is off", files.Notice.Text, StringComparison.Ordinal);
        Assert.StartsWith("Versioning is off", files.VersioningTip, StringComparison.Ordinal);

        section.ResetVersioningCommand.Execute(null);
        Assert.Equal(new VersioningSettings(), host.Settings.Current.Versioning);
        Assert.Equal("_v", section.SuffixBegin);
        Assert.Equal(VersioningCheck.Older, section.SelectedCheck.Value);
    }

    [AvaloniaFact]
    public void Requests_6_files_with_the_same_number_are_both_checked_with_an_alert_next_to_the_name()
    {
        var host = new TestHost();
        host.Window.Show();
        host.Lister.File(@"D:\M\clip_V2.mov").File(@"D:\M\clip_v02.mov").File(@"D:\M\clip_v1.mov");
        host.Import(@"D:\M");
        host.SettleAnalysis();
        var files = host.ViewModel.Files;

        files.CheckVersionsCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(["clip_V2.mov", "clip_v02.mov", "clip_v1.mov"], files.Rows.Where(r => r.IsFile && r.IsChecked == true).Select(r => r.Name).Order(StringComparer.Ordinal));
        var twin = files.Rows.Single(r => r.Name == "clip_V2.mov");
        Assert.True(twin.HasVersionTwin);
        Assert.Contains("clip_v02.mov", twin.VersionTwinTip, StringComparison.Ordinal);
        Assert.False(files.Rows.Single(r => r.Name == "clip_v1.mov").HasVersionTwin);
        Assert.Contains(host.Window.GetVisualDescendants().OfType<Border>(), b => b.Name == "VersionTwinIcon" && b.IsEffectivelyVisible && ReferenceEquals(b.DataContext, twin));
        Assert.Contains("share their version number", files.Notice.Text, StringComparison.Ordinal);
    }
}
