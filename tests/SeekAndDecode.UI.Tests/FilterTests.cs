using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SeekAndDecode.App.ViewModels;
using SeekAndDecode.Core.Listing;

namespace SeekAndDecode.UI.Tests;

/// <summary>Files page filter (spec/30): quick search, advanced conditions, scope of the list commands, saved filters.</summary>
public class FilterTests
{
    private static TestHost Sample()
    {
        var host = new TestHost();
        host.Window.Show();
        Dispatcher.UIThread.RunJobs();
        host.Lister.File(@"D:\M\intro.mp4", 5000).File(@"D:\M\logo.png", 100).File(@"D:\M\Music\theme.wav", 3000)
            .File(@"D:\M\Music\theme_v2.wav", 4000).File(@"D:\M\Renders\final.mov", 9000);
        host.Import(@"D:\M");
        return host;
    }

    private static T Find<T>(TestHost host, string name)
        where T : Control =>
        host.Window.GetVisualDescendants().OfType<T>().First(c => c.Name == name);

    private static string[] FileNames(FilesPageViewModel files) => [.. files.Rows.Where(r => r.IsFile).Select(r => r.Name)];

    private static void Pump() => Dispatcher.UIThread.RunJobs();

    [AvaloniaFact]
    public void Quick_search_shows_matching_files_with_their_folders_and_the_count()
    {
        var host = Sample();
        var files = host.ViewModel.Files;

        files.QuickSearchText = "theme";
        Pump();

        Assert.Equal(["theme.wav", "theme_v2.wav"], FileNames(files));
        Assert.Equal([@"D:\M", "Music"], files.Rows.Where(r => r.IsFolder).Select(r => r.Name));
        Assert.True(files.IsFilterActive);
        Assert.Equal("Showing 2 of 5 files", files.FilterStatusText);
        Assert.True(Find<TextBlock>(host, "FilterStatusTextBlock").IsEffectivelyVisible);

        files.QuickSearchText = "*.mov";
        Assert.Equal(["final.mov"], FileNames(files));

        files.ClearFilterCommand.Execute(null);
        Assert.Equal(5, FileNames(files).Length);
        Assert.False(files.IsFilterActive);
        Assert.Equal("", files.QuickSearchText);
    }

    [AvaloniaFact]
    public void The_search_box_is_always_in_the_window_at_the_left_of_Clear_list()
    {
        var host = Sample();
        var files = host.ViewModel.Files;
        var box = Find<TextBox>(host, "QuickSearchBox");
        var clear = Find<Button>(host, "ClearButton");
        double X(Control c) => c.TranslatePoint(default, host.Window)!.Value.X;
        double Y(Control c) => c.TranslatePoint(default, host.Window)!.Value.Y;

        // Decision R1-1: no Search toggle any more; the box, Folders, Filter and Clear sit in the toolbar row, left of Clear list.
        Assert.True(box.IsEffectivelyVisible);
        Assert.False(Find<Border>(host, "FilterBar").IsVisible); // nothing hidden: no extra row
        var filter = Find<Avalonia.Controls.Primitives.ToggleButton>(host, "FilterToggle");
        var clearFilter = Find<Button>(host, "ClearFilterButton");
        var folders = Find<CheckBox>(host, "SearchFoldersCheck");
        double[] order = [X(box), X(folders), X(filter), X(clearFilter), X(clear)];
        Assert.Equal(order.Order(), order);
        Assert.InRange(Y(box) - Y(clear), -4, 4);
        Assert.Equal("Clear list", clear.Content);

        // Filter opens the conditions in the row below; Clear empties search and conditions.
        files.QuickSearchText = "theme";
        filter.Command!.Execute(null);
        Pump();
        Assert.True(Find<StackPanel>(host, "FilterPanel").IsEffectivelyVisible);
        Assert.Equal(2, FileNames(files).Length);

        clearFilter.Command!.Execute(null);
        filter.Command!.Execute(null);
        Pump();
        Assert.Equal("", files.QuickSearchText);
        Assert.Equal(5, FileNames(files).Length);
        Assert.False(Find<Border>(host, "FilterBar").IsVisible);
        Assert.True(box.IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public void Folders_also_searches_folder_names_and_shows_what_is_inside()
    {
        var host = Sample();
        var files = host.ViewModel.Files;

        files.QuickSearchText = "music";
        Pump();
        Assert.Empty(FileNames(files));

        // Decision R1-2: a matching folder is shown with everything inside it.
        Find<CheckBox>(host, "SearchFoldersCheck").IsChecked = true;
        Pump();
        Assert.True(files.SearchFolders);
        Assert.Equal(["theme.wav", "theme_v2.wav"], FileNames(files));
        Assert.Equal("Showing 2 of 5 files", files.FilterStatusText);

        // Clear empties the text but keeps the option.
        files.ClearFilterCommand.Execute(null);
        Assert.True(files.SearchFolders);
        Assert.Equal(5, FileNames(files).Length);
    }

    [AvaloniaFact]
    public void Ctrl_F_goes_to_the_search_box_and_typing_there_does_not_trigger_list_shortcuts()
    {
        var host = Sample();
        var files = host.ViewModel.Files;
        files.SelectedRow = files.Rows[0];
        Pump();
        Find<ListBox>(host, "FileList").ContainerFromIndex(0)!.Focus();

        host.Window.KeyPressQwerty(PhysicalKey.F, RawInputModifiers.Control);
        Pump();
        var box = Find<TextBox>(host, "QuickSearchBox");
        Assert.True(box.IsFocused);

        host.Window.KeyTextInput("logo");
        host.Window.KeyPressQwerty(PhysicalKey.A, RawInputModifiers.Control);
        Pump();

        Assert.Equal("logo", files.QuickSearchText);
        Assert.Equal(["logo.png"], FileNames(files));
        Assert.Equal(0, files.List.CheckedCount); // Ctrl+A selected the text, it did not check files

        // Ctrl+F again keeps the search (the box is always there) and selects its text
        host.Window.KeyPressQwerty(PhysicalKey.F, RawInputModifiers.Control);
        Pump();
        Assert.True(box.IsFocused);
        Assert.Equal("logo", files.QuickSearchText);
        Assert.Equal(4, box.SelectionEnd - box.SelectionStart);
    }

    [AvaloniaFact]
    public void Panel_conditions_combine_and_invalid_ones_are_reported()
    {
        var host = Sample();
        var files = host.ViewModel.Files;

        files.ToggleFilterPanelCommand.Execute(null);
        Pump();
        Assert.True(Find<StackPanel>(host, "FilterPanel").IsEffectivelyVisible);
        var first = Assert.Single(files.FilterConditions);
        Assert.False(files.IsFilterActive); // an empty condition hides nothing

        first.SelectedField = FilterConditionViewModel.FieldChoices.Single(c => c.Value == FilterField.Type);
        first.SelectedType = FilterConditionViewModel.TypeChoices.Single(c => c.Value == "Audio");
        Assert.Equal(["theme.wav", "theme_v2.wav"], FileNames(files));
        Assert.Equal("Filter (1)", files.FilterButtonText);

        files.AddConditionCommand.Execute(null);
        var second = files.FilterConditions[1];
        second.SelectedField = FilterConditionViewModel.FieldChoices.Single(c => c.Value == FilterField.Size);
        second.Value = "3500";
        Assert.Equal(["theme_v2.wav"], FileNames(files));

        files.SelectedMatch = FilesPageViewModel.MatchChoices[1]; // any
        Assert.Equal(["theme.wav", "theme_v2.wav", "final.mov", "intro.mp4"], FileNames(files)); // folders first: Music, Renders, then the files of D:\M

        files.FilterInvert = true;
        Assert.Equal(["logo.png"], FileNames(files));

        second.SelectedOperator = second.OperatorChoices.Single(c => c.Value == FilterOperator.Between);
        Pump();
        Assert.True(second.ShowValue2);
        second.Value2 = "huge";
        Assert.StartsWith("Condition 2:", files.FilterErrorText, StringComparison.Ordinal);
        Assert.True(Find<TextBlock>(host, "FilterErrorTextBlock").IsEffectivelyVisible);

        files.RemoveConditionCommand.Execute(second);
        Assert.Equal("", files.FilterErrorText);
        Assert.Equal(3, FileNames(files).Length); // not audio
    }

    [AvaloniaFact]
    public void Check_all_invert_and_remove_reach_only_the_files_shown()
    {
        var host = Sample();
        var files = host.ViewModel.Files;
        files.List.SetChecked(files.List.FindFile(@"D:\M\logo.png")!, true);
        files.QuickSearchText = "theme";

        files.CheckAllCommand.Execute(null);
        Assert.Equal(3, files.List.CheckedCount); // logo (hidden) + 2 shown
        Assert.True(files.AllChecked);

        files.InvertCheckedCommand.Execute(null);
        Assert.Equal(1, files.List.CheckedCount);

        files.CheckAllCommand.Execute(null);
        files.RequestRemoveCheckedCommand.Execute(null);
        Assert.Equal("Remove the 2 checked files shown from the list? Checked files hidden by the filter stay. Nothing is deleted from disk.",
            files.RemoveConfirmText);
        files.ConfirmRemoveCheckedCommand.Execute(null);

        files.ClearFilterCommand.Execute(null);
        Assert.Equal(["logo.png", "final.mov", "intro.mp4"], FileNames(files).OrderBy(n => n switch { "logo.png" => 0, "final.mov" => 1, _ => 2 }).ToArray());
        Assert.Equal(1, files.List.CheckedCount);
    }

    [AvaloniaFact]
    public void A_filter_that_hides_everything_says_so()
    {
        var host = Sample();
        var files = host.ViewModel.Files;

        files.QuickSearchText = "nothing like this";
        Pump();

        Assert.Empty(files.Rows);
        Assert.True(files.HasNoMatches);
        Assert.True(Find<StackPanel>(host, "NoMatchesHint").IsEffectivelyVisible);
        Assert.False(files.IsEmpty);
    }

    [AvaloniaFact]
    public void Filters_are_saved_with_a_name_loaded_again_and_deleted()
    {
        var host = Sample();
        var files = host.ViewModel.Files;
        files.ToggleFilterPanelCommand.Execute(null);
        var condition = files.FilterConditions[0];
        condition.SelectedField = FilterConditionViewModel.FieldChoices.Single(c => c.Value == FilterField.Extension);
        condition.Value = "wav";

        Assert.False(files.SaveFilterCommand.CanExecute(null));
        files.FilterSaveName = "Audio WAV";
        files.SaveFilterCommand.Execute(null);

        var saved = Assert.Single(host.Settings.Current.Filters.Saved);
        Assert.Equal("Audio WAV", saved.Name);
        Assert.Equal([new FilterCondition(FilterField.Extension, FilterOperator.Is, "wav")], saved.Filter.Conditions);
        Assert.Equal("Filter \"Audio WAV\" saved.", files.FilterNotice);

        files.ClearFilterCommand.Execute(null);
        Assert.Empty(files.FilterConditions);

        files.SelectedSavedFilter = files.SavedFilters.Single();
        Assert.Equal(["theme.wav", "theme_v2.wav"], FileNames(files));
        Assert.Equal("wav", files.FilterConditions.Single().Value);

        files.DeleteSavedFilterCommand.Execute(null);
        Assert.Empty(host.Settings.Current.Filters.Saved);
        Assert.False(files.HasSavedFilters);
    }

    [AvaloniaFact]
    public void Only_alerts_also_limits_check_all()
    {
        var host = new TestHost();
        host.Window.Show();
        host.Lister.File(@"D:\M\a b.mp4").File(@"D:\M\ok.mp4");
        host.Import(@"D:\M");
        var files = host.ViewModel.Files;

        files.ShowOnlyAlerts = true;
        files.CheckAllCommand.Execute(null);

        Assert.Equal(1, files.List.CheckedCount);
        Assert.Equal("Showing 1 of 2 files", files.FilterStatusText);
    }
}
