using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using SeekAndDecode.App.ViewModels;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Settings;

namespace SeekAndDecode.UI.Tests;

/// <summary>Settings > Filter fields decides what the field box of a condition lists (spec/30).</summary>
public class FilterFieldsTests
{
    private static readonly FilterField[] Defaults =
        [FilterField.Name, FilterField.Extension, FilterField.Size, FilterField.VideoCodec, FilterField.Resolution, FilterField.FrameRate];

    private static TestHost Host(Func<AppSettings, AppSettings>? settings = null)
    {
        var host = new TestHost(savedSettings: settings);
        host.Window.Show();
        Dispatcher.UIThread.RunJobs();
        return host;
    }

    private static FilterConditionViewModel NewCondition(TestHost host)
    {
        host.ViewModel.Files.AddConditionCommand.Execute(null);
        return host.ViewModel.Files.FilterConditions[^1];
    }

    private static FilterFieldItem Item(TestHost host, FilterField field) => host.ViewModel.Settings.FilterFields.Fields.Single(f => f.Field == field);

    [AvaloniaFact]
    public void By_default_a_condition_lists_only_the_six_chosen_fields_starting_with_name()
    {
        var condition = NewCondition(Host());

        Assert.Equal(Defaults, condition.ShownFieldChoices.Select(c => c.Value));
        Assert.Equal(FilterField.Name, condition.SelectedField.Value);
    }

    [AvaloniaFact]
    public void Turning_a_field_on_or_off_in_settings_updates_an_open_condition_and_is_saved()
    {
        var host = Host();
        var condition = NewCondition(host);

        Item(host, FilterField.BitDepth).IsOn = true;
        Item(host, FilterField.Size).IsOn = false;
        Dispatcher.UIThread.RunJobs();

        Assert.Contains(condition.ShownFieldChoices, c => c.Value == FilterField.BitDepth);
        Assert.DoesNotContain(condition.ShownFieldChoices, c => c.Value == FilterField.Size);
        Assert.Contains(FilterField.BitDepth, host.Settings.Current.Filters.ShownFields);
        Assert.DoesNotContain(FilterField.Size, host.Settings.Current.Filters.ShownFields);
    }

    [AvaloniaFact]
    public void A_field_turned_off_stays_in_the_condition_using_it_and_the_filter_keeps_working()
    {
        var host = Host();
        host.Lister.File(@"D:\M\big.mp4", 5000).File(@"D:\M\small.mp4", 10);
        host.Import(@"D:\M");
        host.SettleAnalysis();
        var files = host.ViewModel.Files;
        var condition = NewCondition(host);
        condition.SelectedField = FilterConditionViewModel.FieldChoices.Single(c => c.Value == FilterField.Size);
        condition.SelectedOperator = condition.OperatorChoices.First(c => c.Value == FilterOperator.AtLeast);
        condition.Value = "1 KB";
        Dispatcher.UIThread.RunJobs();
        Assert.DoesNotContain(files.Rows, r => r.Name == "small.mp4");

        Item(host, FilterField.Size).IsOn = false;
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(FilterField.Size, condition.SelectedField.Value);
        Assert.Contains(condition.ShownFieldChoices, c => c.Value == FilterField.Size);
        Assert.DoesNotContain(files.Rows, r => r.Name == "small.mp4");
        Assert.DoesNotContain(NewCondition(host).ShownFieldChoices, c => c.Value == FilterField.Size);
    }

    [AvaloniaFact]
    public void A_saved_filter_on_a_field_not_offered_loads_with_its_field()
    {
        var saved = new SavedFilter("deep", new ListFilter { Conditions = new([new FilterCondition(FilterField.BitDepth, FilterOperator.AtLeast, "10")]) });
        var host = Host(s => s with { Filters = s.Filters with { Saved = new([saved]) } });
        var files = host.ViewModel.Files;

        files.SelectedSavedFilter = files.SavedFilters.Single();
        Dispatcher.UIThread.RunJobs();

        var condition = Assert.Single(files.FilterConditions);
        Assert.Equal(FilterField.BitDepth, condition.SelectedField.Value);
        Assert.Contains(condition.ShownFieldChoices, c => c.Value == FilterField.BitDepth);
    }

    [AvaloniaFact]
    public void The_last_field_left_on_cannot_be_turned_off_and_a_new_condition_starts_on_it()
    {
        var host = Host();
        foreach (var field in Defaults.Where(f => f != FilterField.FrameRate))
        {
            Item(host, field).IsOn = false;
        }

        Assert.False(Item(host, FilterField.FrameRate).CanChange);
        Assert.True(Item(host, FilterField.Name).CanChange);
        Assert.Equal(FilterField.FrameRate, NewCondition(host).SelectedField.Value);

        host.ViewModel.Settings.FilterFields.DefaultFieldsCommand.Execute(null);
        Assert.True(Item(host, FilterField.Name).IsOn);
        Assert.False(Item(host, FilterField.Type).IsOn);
        Assert.True(Item(host, FilterField.FrameRate).CanChange);
    }
}
