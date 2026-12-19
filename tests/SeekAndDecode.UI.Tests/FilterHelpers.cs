using Avalonia.Threading;
using SeekAndDecode.App.ViewModels;
using SeekAndDecode.Core.Listing;

namespace SeekAndDecode.UI.Tests;

internal static class FilterHelpers
{
    /// <summary>
    /// A filter condition "Video codec contains <paramref name="codec"/>": besides other codecs it leaves out the files whose values are not
    /// known yet, for example a file waiting for its analysis again (spec/30 "Values not known yet").
    /// </summary>
    public static void FilterOnVideoCodec(this FilesPageViewModel files, string codec)
    {
        files.AddConditionCommand.Execute(null);
        var condition = files.FilterConditions[^1];
        condition.SelectedField = FilterConditionViewModel.FieldChoices.Single(c => c.Value == FilterField.VideoCodec);
        condition.SelectedOperator = condition.OperatorChoices.Single(c => c.Value == FilterOperator.Contains);
        condition.Value = codec;
        Dispatcher.UIThread.RunJobs();
    }
}
