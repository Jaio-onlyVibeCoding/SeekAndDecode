using Avalonia;
using Avalonia.Controls;
using SeekAndDecode.Core.Listing;

namespace SeekAndDecode.App.Views;

/// <summary>The lines of a Details window in columns: When, Name, Folder, What (decision R3-1).</summary>
public sealed partial class FileDetailsTable : UserControl
{
    public static readonly StyledProperty<IReadOnlyList<FileDetailRow>?> RowsProperty =
        AvaloniaProperty.Register<FileDetailsTable, IReadOnlyList<FileDetailRow>?>(nameof(Rows));

    public static readonly StyledProperty<string> WhatHeaderProperty =
        AvaloniaProperty.Register<FileDetailsTable, string>(nameof(WhatHeader), "What");

    /// <summary>The width of the When column: 64 for a time, more for a date and time (the history of a watched folder).</summary>
    public static readonly StyledProperty<double> WhenWidthProperty =
        AvaloniaProperty.Register<FileDetailsTable, double>(nameof(WhenWidth), 64);

    public static readonly DirectProperty<FileDetailsTable, bool> HasWhenProperty =
        AvaloniaProperty.RegisterDirect<FileDetailsTable, bool>(nameof(HasWhen), t => t.HasWhen);

    private bool _hasWhen;

    public FileDetailsTable()
    {
        InitializeComponent();
    }

    public IReadOnlyList<FileDetailRow>? Rows
    {
        get => GetValue(RowsProperty);
        set => SetValue(RowsProperty, value);
    }

    public double WhenWidth
    {
        get => GetValue(WhenWidthProperty);
        set => SetValue(WhenWidthProperty, value);
    }

    /// <summary>The title of the last column ("Reason", "What happened").</summary>
    public string WhatHeader
    {
        get => GetValue(WhatHeaderProperty);
        set => SetValue(WhatHeaderProperty, value);
    }

    /// <summary>Some line has a time: the When column shows.</summary>
    public bool HasWhen
    {
        get => _hasWhen;
        private set => SetAndRaise(HasWhenProperty, ref _hasWhen, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == RowsProperty)
        {
            HasWhen = Rows?.Any(r => r.When.Length > 0) == true;
        }
    }
}
