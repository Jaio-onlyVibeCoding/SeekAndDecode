using System.Globalization;
using SeekAndDecode.Core.Ltc;

namespace SeekAndDecode.Core.Settings;

/// <summary>
/// The Timecoder page (spec/58 "Settings"): every field remembers its last value; the file name is not stored (always proposed again).
/// The timecode fields keep the text as typed, so a value being corrected comes back as it was; the page marks what is invalid.
/// </summary>
public sealed record TimecoderSettings
{
    public const string DefaultStart = "00:00:00:00";
    public const string DefaultDuration = "00:10:00:00";

    /// <summary>The end of the default duration at the default rate (25 fps, 10 minutes from 00:00:00:00).</summary>
    public const string DefaultEnd = "00:09:59:24";

    public const int DefaultSampleRate = 48000;
    public const int DefaultBitDepth = 24;
    public const int DefaultChannels = 1;
    public const int DefaultLevelDbfs = -6;
    public const int MinLevelDbfs = -24;
    public const int MaxLevelDbfs = -6;
    public const string DefaultUserBits = "00000000";

    public static IReadOnlyList<int> SampleRates { get; } = [44100, 48000, 96000];

    public static IReadOnlyList<int> BitDepths { get; } = [16, 24];

    /// <summary>Longer texts are cut when the settings are read.</summary>
    private const int MaxFieldLength = 32;

    private const int MaxFolderLength = 1024;

    public LtcFrameRate FrameRate { get; init; } = LtcFrameRate.Fps25;

    public string Start { get; init; } = DefaultStart;

    public LtcLengthMode LengthMode { get; init; } = LtcLengthMode.Duration;

    public string Duration { get; init; } = DefaultDuration;

    public string End { get; init; } = DefaultEnd;

    /// <summary>Empty until the user chooses one: "Add to queue" waits for it (spec/58).</summary>
    public string OutputFolder { get; init; } = "";

    public int SampleRate { get; init; } = DefaultSampleRate;

    public int BitDepth { get; init; } = DefaultBitDepth;

    /// <summary>1 mono, 2 stereo (the same signal on both).</summary>
    public int Channels { get; init; } = DefaultChannels;

    /// <summary>Peak level in whole dBFS (decision M5d-3).</summary>
    public int LevelDbfs { get; init; } = DefaultLevelDbfs;

    /// <summary>8 hex digits as typed.</summary>
    public string UserBits { get; init; } = DefaultUserBits;

    public const string DefaultBatchOffset = "01:00:00:00";

    /// <summary>The Batch expander is open: only then the batch counts (decision M5d-7).</summary>
    public bool BatchOpen { get; init; }

    /// <summary>Files of the batch, 1 to <see cref="LtcBatch.MaxFiles"/>.</summary>
    public int BatchFiles { get; init; } = 1;

    /// <summary>From the start of one file to the start of the next, as typed.</summary>
    public string BatchOffset { get; init; } = DefaultBatchOffset;

    /// <summary>The folder the Read tab opened last (its Browse starts there; spec/58 "Read tab").</summary>
    public string ReadFolder { get; init; } = "";

    /// <summary>The channel the Read tab listens to on a stereo stream (decision M5d2-1).</summary>
    public LtcChannel ReadChannel { get; init; } = LtcChannel.Left;

    /// <summary>The tool shown last, Generate or Read (sidebar sub-items, decision M5d2-4): the page opens on it.</summary>
    public TimecoderTool LastTool { get; init; }

    /// <summary>Values from an old or damaged file: unknown choices get the defaults, the level is kept in range, long texts are cut.</summary>
    public TimecoderSettings Normalized() => this with
    {
        FrameRate = Enum.IsDefined(FrameRate) ? FrameRate : LtcFrameRate.Fps25,
        Start = Cut(Start, MaxFieldLength),
        LengthMode = Enum.IsDefined(LengthMode) ? LengthMode : LtcLengthMode.Duration,
        Duration = Cut(Duration, MaxFieldLength),
        End = Cut(End, MaxFieldLength),
        OutputFolder = Cut(OutputFolder, MaxFolderLength),
        SampleRate = SampleRates.Contains(SampleRate) ? SampleRate : DefaultSampleRate,
        BitDepth = BitDepths.Contains(BitDepth) ? BitDepth : DefaultBitDepth,
        Channels = Channels is 1 or 2 ? Channels : DefaultChannels,
        LevelDbfs = Math.Clamp(LevelDbfs, MinLevelDbfs, MaxLevelDbfs),
        UserBits = Cut(UserBits, MaxFieldLength),
        BatchFiles = Math.Clamp(BatchFiles, 1, LtcBatch.MaxFiles),
        BatchOffset = Cut(BatchOffset, MaxFieldLength),
        ReadFolder = Cut(ReadFolder, MaxFolderLength),
        ReadChannel = Enum.IsDefined(ReadChannel) ? ReadChannel : LtcChannel.Left,
        LastTool = Enum.IsDefined(LastTool) ? LastTool : TimecoderTool.Generate,
    };

    /// <summary>The user bits as a number, or the reason the text is refused (exactly 8 hex digits).</summary>
    public static (uint Value, string? Error) ParseUserBits(string? text)
    {
        var trimmed = (text ?? "").Trim();
        return trimmed.Length == 8 && uint.TryParse(trimmed, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var value)
            ? (value, null)
            : (0u, "Write 8 hex digits (0-9, A-F)");
    }

    private static string Cut(string? text, int max) => text is null ? "" : text.Length > max ? text[..max] : text;
}

/// <summary>The two tools of the Timecoder page, shown as sidebar sub-items (decision M5d2-4).</summary>
public enum TimecoderTool
{
    Generate,
    Read,
}
