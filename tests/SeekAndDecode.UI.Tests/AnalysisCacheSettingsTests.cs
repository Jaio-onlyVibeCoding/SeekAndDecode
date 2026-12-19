using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace SeekAndDecode.UI.Tests;

public class AnalysisCacheSettingsTests
{
    private static readonly DateTime Date = new(2026, 11, 6, 10, 0, 0, DateTimeKind.Utc);

    private static TestHost OpenSettings()
    {
        var host = new TestHost();
        host.Window.Show();
        host.ViewModel.NavigateCommand.Execute(host.ViewModel.Settings);
        Dispatcher.UIThread.RunJobs();
        return host;
    }

    private static T Find<T>(TestHost host, string name)
        where T : Control =>
        host.Window.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    private static async Task SaveOneResultAsync(TestHost host)
    {
        host.Settings.Update(s => s with { SaveAnalysisCache = true });
        await host.AnalysisCache.TryGetAsync("a.mp4", 1, Date, "tool", TestContext.Current.CancellationToken);
        host.AnalysisCache.Store("a.mp4", 1, Date, "tool", "{}");
        await host.AnalysisCache.FlushAsync();
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public void The_box_is_off_by_default_and_with_nothing_saved_the_button_is_disabled()
    {
        var host = OpenSettings();

        Assert.False(host.Settings.Current.SaveAnalysisCache);
        Assert.False(Find<CheckBox>(host, "SaveAnalysisCacheBox").IsChecked);
        var button = Find<Button>(host, "DeleteCacheButton");
        Assert.Equal("Delete Cache", button.Content);
        Assert.False(button.IsEffectivelyEnabled);
    }

    [AvaloniaFact]
    public void The_button_is_to_the_left_of_the_box_and_both_are_under_the_message()
    {
        var host = OpenSettings();
        var button = Find<Button>(host, "DeleteCacheButton");
        var box = Find<CheckBox>(host, "SaveAnalysisCacheBox");
        var message = Find<SelectableTextBlock>(host, "AnalysisCacheFilePathText");

        var buttonAt = button.TranslatePoint(default, host.Window)!.Value;
        var boxAt = box.TranslatePoint(default, host.Window)!.Value;
        var messageAt = message.TranslatePoint(new Point(0, message.Bounds.Height), host.Window)!.Value;

        Assert.True(buttonAt.X + button.Bounds.Width <= boxAt.X);
        Assert.True(buttonAt.Y >= messageAt.Y);
        Assert.True(boxAt.Y >= messageAt.Y);
    }

    [AvaloniaFact]
    public void The_two_Delete_cache_buttons_have_the_same_width_and_left_edge()
    {
        var host = OpenSettings();
        var cache = Find<Button>(host, "DeleteCacheButton");
        var watch = Find<Button>(host, "DeleteWatchCacheButton");

        var cacheAt = cache.TranslatePoint(default, host.Window)!.Value;
        var watchAt = watch.TranslatePoint(default, host.Window)!.Value;

        Assert.Equal(cache.Bounds.Width, watch.Bounds.Width, 0.5);
        Assert.Equal(cacheAt.X, watchAt.X, 0.5);
        Assert.True(watchAt.Y > cacheAt.Y);
    }

    [AvaloniaFact]
    public void Storage_says_where_the_settings_and_the_cache_are_saved()
    {
        var host = OpenSettings();

        Assert.Equal(TestHost.Location.SettingsFile, Find<SelectableTextBlock>(host, "SettingsFilePathText").Text);
        Assert.Equal(TestHost.Location.AnalysisCacheFile, Find<SelectableTextBlock>(host, "AnalysisCacheFilePathText").Text);
        Assert.Equal("Save analysis cache", Find<CheckBox>(host, "SaveAnalysisCacheBox").Content);
    }

    [AvaloniaFact]
    public void Ticking_the_box_saves_the_choice_and_reset_turns_it_off()
    {
        var host = OpenSettings();
        var box = Find<CheckBox>(host, "SaveAnalysisCacheBox");

        box.IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        Assert.True(host.Settings.Current.SaveAnalysisCache);

        host.Settings.ResetToDefaults();
        Dispatcher.UIThread.RunJobs();
        Assert.False(host.Settings.Current.SaveAnalysisCache);
        Assert.False(box.IsChecked);
    }

    [AvaloniaFact]
    public async Task Delete_Cache_is_enabled_once_something_is_saved_and_deletes_it_while_the_box_stays_as_it_is()
    {
        var host = OpenSettings();
        var button = Find<Button>(host, "DeleteCacheButton");
        await SaveOneResultAsync(host);
        Assert.True(button.IsEffectivelyEnabled);
        Assert.Contains("MB", host.ViewModel.Settings.DeleteCacheTip, StringComparison.Ordinal);
        Assert.True(File.Exists(host.AnalysisCacheFile));

        await host.ViewModel.Settings.DeleteCacheCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();

        Assert.False(File.Exists(host.AnalysisCacheFile));
        Assert.False(button.IsEffectivelyEnabled);
        Assert.True(host.Settings.Current.SaveAnalysisCache);
        Assert.Equal("No analysis results saved.", host.ViewModel.Settings.DeleteCacheTip);
    }

    [AvaloniaFact]
    public async Task Turning_the_box_off_keeps_what_is_saved_and_it_can_still_be_deleted()
    {
        var host = OpenSettings();
        var button = Find<Button>(host, "DeleteCacheButton");
        await SaveOneResultAsync(host);

        Find<CheckBox>(host, "SaveAnalysisCacheBox").IsChecked = false;
        Dispatcher.UIThread.RunJobs();

        Assert.True(File.Exists(host.AnalysisCacheFile));
        Assert.True(button.IsEffectivelyEnabled);
        await host.ViewModel.Settings.DeleteCacheCommand.ExecuteAsync(null);
        Assert.False(File.Exists(host.AnalysisCacheFile));
    }
}
