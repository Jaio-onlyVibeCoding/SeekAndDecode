using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace SeekAndDecode.UI.Tests;

/// <summary>Settings > Storage > Allow overwriting files (decision R2-3).</summary>
public class AllowOverwritingSettingsTests
{
    [AvaloniaFact]
    public void The_box_is_in_Storage_off_by_default_and_saves_the_setting()
    {
        var host = new TestHost();
        host.Window.Show();
        host.ViewModel.NavigateCommand.Execute(host.ViewModel.Settings);
        Dispatcher.UIThread.RunJobs();
        host.Window.UpdateLayout();

        var box = host.Window.GetVisualDescendants().OfType<CheckBox>().Single(c => c.Name == "AllowOverwritingFilesBox");
        var storage = host.Window.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "StorageCard");
        Assert.Contains(box, storage.GetVisualDescendants());
        Assert.False(host.Settings.Current.AllowOverwritingFiles);
        Assert.False(box.IsChecked);
        Assert.Equal("Allow overwriting files", box.Content);

        box.IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        Assert.True(host.Settings.Current.AllowOverwritingFiles);

        box.IsChecked = false;
        Dispatcher.UIThread.RunJobs();
        Assert.False(host.Settings.Current.AllowOverwritingFiles);
    }
}
