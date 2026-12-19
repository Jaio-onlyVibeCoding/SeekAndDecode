using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;

namespace SeekAndDecode.App.Views;

/// <summary>
/// The list of the Files page: a ListBox whose rows build their controls once and keep them (batch 2 bugs, 2026-11-15).
/// With a plain ItemTemplate, Avalonia 12 takes a row out of the panel when it scrolls away and prepares it again while it is out of the tree:
/// its ContentPresenter then drops the row's controls and builds them again from the template (about 6 ms a row, so scrolling was slow and
/// Open all folders blocked for seconds). Here each container builds <see cref="RowTemplate"/> once and holds it as its content, so a reused
/// row only takes the DataContext of its new file.
/// </summary>
public sealed class FileListBox : ListBox
{
    public static readonly StyledProperty<IDataTemplate?> RowTemplateProperty =
        AvaloniaProperty.Register<FileListBox, IDataTemplate?>(nameof(RowTemplate));

    /// <summary>The row's controls, built once per container; their DataContext is the row's view model.</summary>
    public IDataTemplate? RowTemplate
    {
        get => GetValue(RowTemplateProperty);
        set => SetValue(RowTemplateProperty, value);
    }

    protected override Type StyleKeyOverride => typeof(ListBox);

    protected override Control CreateContainerForItemOverride(object? item, int index, object? recycleKey) => new FileListItem(RowTemplate);
}

/// <summary>A row of <see cref="FileListBox"/>: its content is built once and never replaced.</summary>
public sealed class FileListItem : ListBoxItem
{
    public FileListItem(IDataTemplate? rowTemplate)
    {
        // Template priority, not a local value: ItemsControl sets the content only when none is set and clears only a local value on recycling,
        // so the controls stay. No ContentTemplate: a control as content is shown as it is, with the DataContext of the container.
        if (rowTemplate?.Build(null) is { } row)
        {
            SetValue(ContentProperty, row, BindingPriority.Template);
        }
    }

    protected override Type StyleKeyOverride => typeof(ListBoxItem);
}
