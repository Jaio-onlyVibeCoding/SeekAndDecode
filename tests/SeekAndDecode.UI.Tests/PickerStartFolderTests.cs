using SeekAndDecode.App.Services;

namespace SeekAndDecode.UI.Tests;

/// <summary>User report 2026-11-16 (a test server): the folder window hung on a remembered share whose name did not answer.</summary>
public class PickerStartFolderTests
{
    private const string Documents = @"C:\Users\Me\Documents";
    private const string Share = @"\\server-off\Projects\objects";

    [Fact]
    public async Task Without_a_last_folder_the_window_opens_on_documents()
    {
        var start = new PickerStartFolder(_ => true) { Fallback = Documents };

        Assert.Equal(Documents, await start.ChooseAsync());
    }

    [Fact]
    public async Task The_last_folder_is_used_when_it_answers()
    {
        var start = new PickerStartFolder(path => path == Share) { Fallback = Documents };
        start.Remember(Share);
        start.Remember(null); // a cancelled window keeps the last one

        Assert.Equal(Share, await start.ChooseAsync());
    }

    [Fact]
    public async Task A_folder_that_does_not_answer_in_time_or_is_gone_gives_documents_without_waiting_for_it()
    {
        using var never = new ManualResetEventSlim(false);
        var start = new PickerStartFolder(_ => never.Wait(TimeSpan.FromSeconds(30)), TimeSpan.FromMilliseconds(200)) { Fallback = Documents };
        start.Remember(Share);
        var watch = System.Diagnostics.Stopwatch.StartNew();

        Assert.Equal(Documents, await start.ChooseAsync());
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(20), $"{watch.ElapsedMilliseconds} ms"); // the folder holds 30 s; a busy test run is slow
        never.Set();

        var gone = new PickerStartFolder(_ => false) { Fallback = Documents };
        gone.Remember(Share);
        Assert.Equal(Documents, await gone.ChooseAsync());

        var failing = new PickerStartFolder(_ => throw new IOException("The network name cannot be found.")) { Fallback = Documents };
        failing.Remember(Share);
        Assert.Equal(Documents, await failing.ChooseAsync());
    }
}
