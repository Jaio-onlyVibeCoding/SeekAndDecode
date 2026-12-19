using System.Globalization;
using SeekAndDecode.Core.Collections;
using SeekAndDecode.Core.Media;

namespace SeekAndDecode.Core.Listing;

/// <summary>The columns of the file list in their starting order (spec/40): Name first, Size last. The user can drag them into another order (decision M5-12).</summary>
public enum ListColumn
{
    Name,
    Extension,
    Type,
    VideoCodec,
    AudioCodec,
    Resolution,
    Width,
    Height,
    TotalPixels,
    AspectRatio,
    FrameRate,
    Bitrate,
    SampleRate,
    AlphaChannel,
    BitDepth,
    Interlaced,
    DurationSeconds,
    DurationFrames,
    NameAlerts,
    DateModified,
    DateCreated,
    Size,
}

/// <summary>One column as the user set it (saved in the settings).</summary>
public sealed record ColumnSetting(ListColumn Column, bool Visible, double Width);

/// <summary>Titles, default widths, alignment and cell values of the columns. Pure.</summary>
public static class ListColumns
{
    /// <summary>Space at the left and at the right of the text of a cell, Name excluded.</summary>
    public const double CellPadding = 8;

    public const double MinWidth = 40;
    public const double MaxWidth = 2000;
    public const double DefaultNameWidth = 360;

    /// <summary>Every column in the starting order.</summary>
    public static IReadOnlyList<ListColumn> All { get; } = Enum.GetValues<ListColumn>();

    public static EquatableArray<ColumnSetting> Defaults { get; } = new(All.Select(c => new ColumnSetting(c, IsVisibleByDefault(c), DefaultWidth(c))));

    /// <summary>In a media column of an analysed file: this file has no such value (an audio file has no resolution).</summary>
    public const string MissingValue = "-";

    public const string MissingValueTip = "This file does not have this value";

    public static string Title(ListColumn column) => column switch
    {
        ListColumn.Name => "Name",
        ListColumn.Extension => "Extension",
        ListColumn.Type => "Type",
        ListColumn.NameAlerts => "Name alerts",
        ListColumn.DateModified => "Date modified",
        ListColumn.DateCreated => "Date created",
        ListColumn.Size => "Size",
        _ => MediaFieldOf(column) is { } field ? MediaValues.DisplayName(field) : column.ToString(),
    };

    /// <summary>Spec/40: Name, Extension, Video codec, Resolution, Frame rate, Size.</summary>
    public static bool IsVisibleByDefault(ListColumn column) =>
        column is ListColumn.Name or ListColumn.Extension or ListColumn.VideoCodec or ListColumn.Resolution or ListColumn.FrameRate or ListColumn.Size;

    public static double DefaultWidth(ListColumn column) => column switch
    {
        ListColumn.Name => DefaultNameWidth,
        ListColumn.Extension => 76,
        ListColumn.Type => 64,
        ListColumn.VideoCodec => 120,
        ListColumn.AudioCodec => 100,
        ListColumn.Resolution => 96,
        ListColumn.TotalPixels => 96,
        ListColumn.AspectRatio => 90,
        ListColumn.Bitrate => 96,
        ListColumn.AlphaChannel => 96,
        ListColumn.DurationSeconds => 124,
        ListColumn.DurationFrames => 116,
        ListColumn.NameAlerts => 160,
        ListColumn.DateModified or ListColumn.DateCreated => 124,
        ListColumn.Size => 96,
        _ => 86,
    };

    public static bool IsRightAligned(ListColumn column) => column switch
    {
        ListColumn.Size or ListColumn.Width or ListColumn.Height or ListColumn.TotalPixels or ListColumn.FrameRate or ListColumn.Bitrate
            or ListColumn.SampleRate or ListColumn.BitDepth or ListColumn.DurationSeconds or ListColumn.DurationFrames => true,
        _ => false,
    };

    /// <summary>The media value behind a column; null for the columns that need no analysis.</summary>
    public static MediaField? MediaFieldOf(ListColumn column) => column switch
    {
        ListColumn.VideoCodec => MediaField.VideoCodec,
        ListColumn.AudioCodec => MediaField.AudioCodec,
        ListColumn.Resolution => MediaField.Resolution,
        ListColumn.Type => MediaField.Type,
        ListColumn.Width => MediaField.Width,
        ListColumn.Height => MediaField.Height,
        ListColumn.TotalPixels => MediaField.TotalPixels,
        ListColumn.AspectRatio => MediaField.AspectRatio,
        ListColumn.FrameRate => MediaField.FrameRate,
        ListColumn.Bitrate => MediaField.Bitrate,
        ListColumn.SampleRate => MediaField.SampleRate,
        ListColumn.AlphaChannel => MediaField.AlphaChannel,
        ListColumn.BitDepth => MediaField.BitDepth,
        ListColumn.Interlaced => MediaField.Interlaced,
        ListColumn.DurationSeconds => MediaField.DurationSeconds,
        ListColumn.DurationFrames => MediaField.DurationFrames,
        _ => null,
    };

    /// <summary>
    /// Every column once, in the saved order (columns missing from it follow in the starting order): saved values where they exist and make
    /// sense, defaults otherwise. Name can never be hidden.
    /// </summary>
    public static EquatableArray<ColumnSetting> Normalize(IEnumerable<ColumnSetting?>? saved)
    {
        var byColumn = new Dictionary<ListColumn, ColumnSetting>();
        var order = new List<ListColumn>();
        foreach (var setting in saved ?? [])
        {
            if (setting is not null && Enum.IsDefined(setting.Column) && byColumn.TryAdd(setting.Column, setting))
            {
                order.Add(setting.Column);
            }
        }

        order.AddRange(All.Where(c => !byColumn.ContainsKey(c)));
        return new EquatableArray<ColumnSetting>(order.Select(column =>
        {
            var found = byColumn.GetValueOrDefault(column);
            var width = found is not null && double.IsFinite(found.Width) ? Math.Clamp(found.Width, MinWidth, MaxWidth) : DefaultWidth(column);
            return new ColumnSetting(column, column == ListColumn.Name || (found?.Visible ?? IsVisibleByDefault(column)), width);
        }));
    }

    /// <summary>The text and tooltip of a file's cell. Media values stay empty until the file is analysed. Name has its own cell.</summary>
    public static MediaValue ReadFile(FileNode file, ListColumn column)
    {
        ArgumentNullException.ThrowIfNull(file);
        switch (column)
        {
            case ListColumn.Extension:
                return new MediaValue(ExtensionOf(file.Name));
            case ListColumn.Type:
                return new MediaValue(file.EffectiveKind.ToString());
            case ListColumn.NameAlerts:
                return file.Alerts.HasIssues ? new MediaValue(file.Alerts.ShortSummary, file.Alerts.Describe()) : MediaValue.Empty;
            case ListColumn.Size:
                return new MediaValue(SizeFormatter.Format(file.Size), SizeFormatter.FormatExact(file.Size));
            case ListColumn.DateModified:
                return DateValue(file.ModifiedUtc);
            case ListColumn.DateCreated:
                return DateValue(file.CreatedUtc);
            default:
                return MediaFieldOf(column) is { } field && file.Media is { } media ? MediaValues.Read(media, field) : MediaValue.Empty;
        }
    }

    /// <summary>
    /// A date column (decision R2-8): local time as "2026-11-15 14:30", seconds in the tooltip; empty when the listing gave no date.
    /// The number is the UTC ticks, for the sort.
    /// </summary>
    public static MediaValue DateValue(DateTime utc)
    {
        if (utc == default)
        {
            return MediaValue.Empty;
        }

        var local = DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToLocalTime();
        return new MediaValue(
            local.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
            local.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            utc.Ticks);
    }

    private static string ExtensionOf(string name)
    {
        var dot = name.LastIndexOf('.');
        return dot < 0 || dot == name.Length - 1 ? "" : name[(dot + 1)..].ToLower(CultureInfo.InvariantCulture);
    }
}
