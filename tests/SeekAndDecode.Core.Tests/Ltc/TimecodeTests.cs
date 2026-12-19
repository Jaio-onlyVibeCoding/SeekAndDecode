using SeekAndDecode.Core.Ltc;
using SeekAndDecode.Core.Settings;

namespace SeekAndDecode.Core.Tests.Ltc;

/// <summary>Timecode labels, drop-frame counting, fields, spans, names and settings of the Timecoder (spec/58, decision M5d-3).</summary>
public class TimecodeTests
{
    private static readonly LtcRateInfo Df = LtcRateInfo.Of(LtcFrameRate.Fps29_97Df);
    private static readonly LtcRateInfo Pal = LtcRateInfo.Of(LtcFrameRate.Fps25);

    [Theory]
    [InlineData(LtcFrameRate.Fps23_976, 2_073_600)]
    [InlineData(LtcFrameRate.Fps24, 2_073_600)]
    [InlineData(LtcFrameRate.Fps25, 2_160_000)]
    [InlineData(LtcFrameRate.Fps29_97Ndf, 2_592_000)]
    [InlineData(LtcFrameRate.Fps29_97Df, 2_589_408)]
    [InlineData(LtcFrameRate.Fps30, 2_592_000)]
    public void A_day_has_the_frames_of_its_counting(LtcFrameRate rate, long frames) =>
        Assert.Equal(frames, LtcRateInfo.Of(rate).FramesPerDay);

    [Theory]
    [InlineData("00:00:59;29", "00:01:00;02")]
    [InlineData("00:09:59;29", "00:10:00;00")]
    [InlineData("00:10:00;00", "00:10:00;01")]
    [InlineData("00:10:59;29", "00:11:00;02")]
    [InlineData("23:59:59;29", "00:00:00;00")]
    public void Drop_frame_skips_00_and_01_except_every_tenth_minute(string label, string next)
    {
        var value = TimecodeParser.ParseTimecode(label, Df).Value;
        var frame = Df.FrameNumber(value.Hours, value.Minutes, value.Seconds, value.Frames);

        Assert.Equal(next, Df.LabelOf(frame + 1).Format(Df));
    }

    [Theory]
    [InlineData(LtcFrameRate.Fps29_97Df)]
    [InlineData(LtcFrameRate.Fps25)]
    [InlineData(LtcFrameRate.Fps23_976)]
    public void Every_frame_number_of_a_day_has_one_label_and_back(LtcFrameRate rate)
    {
        var info = LtcRateInfo.Of(rate);
        var previous = info.LabelOf(-1);
        for (long n = 0; n < info.FramesPerDay; n++)
        {
            var label = info.LabelOf(n);
            Assert.False(info.IsDroppedLabel(label.Minutes, label.Seconds, label.Frames));
            if (info.FrameNumber(label.Hours, label.Minutes, label.Seconds, label.Frames) != n)
            {
                Assert.Fail($"{label} is not frame {n}");
            }

            Assert.NotEqual(previous, label);
            previous = label;
        }

        Assert.Equal(new Timecode(23, 59, 59, info.FramesPerSecond - 1), previous);
    }

    [Theory]
    [InlineData("00:01:00;00")]
    [InlineData("00:01:00;01")]
    [InlineData("12:59:00:01")]
    public void Drop_frame_labels_that_never_exist_are_refused(string text)
    {
        var parse = TimecodeParser.ParseTimecode(text, Df);

        Assert.False(parse.IsValid);
        Assert.Contains("does not exist in drop-frame", parse.Error, StringComparison.Ordinal);
        Assert.True(TimecodeParser.ParseTimecode(text, LtcRateInfo.Of(LtcFrameRate.Fps29_97Ndf)).IsValid);
    }

    [Theory]
    [InlineData("1000000", 1, 0, 0, 0)]
    [InlineData("500", 0, 0, 5, 0)]
    [InlineData("12345678", 12, 34, 56, 78 % 100)]
    [InlineData("01:02:03:04", 1, 2, 3, 4)]
    [InlineData(" 1:2:3:4 ", 1, 2, 3, 4)]
    [InlineData("01:02:03;04", 1, 2, 3, 4)]
    public void Timecode_fields_take_the_full_form_or_digits_filled_from_the_right(string text, int h, int m, int s, int f)
    {
        var rate = LtcRateInfo.Of(LtcFrameRate.Fps30);
        var parse = TimecodeParser.ParseTimecode(text, rate);

        if (f >= rate.FramesPerSecond)
        {
            Assert.Equal("Frames go from 00 to 29 at 30", parse.Error);
            return;
        }

        Assert.True(parse.IsValid, parse.Error);
        Assert.Equal(new Timecode(h, m, s, f), parse.Value);
    }

    [Theory]
    [InlineData("", "Write a timecode as hh:mm:ss:ff")]
    [InlineData("123456789", "At most 8 digits (hhmmssff)")]
    [InlineData("01:00:00", "Write a timecode as hh:mm:ss:ff")]
    [InlineData("01;00:00:00", "Write a timecode as hh:mm:ss:ff")]
    [InlineData("01:00:00:0a", "Write a timecode as hh:mm:ss:ff")]
    [InlineData("01:60:00:00", "Minutes go from 00 to 59")]
    [InlineData("01:00:60:00", "Seconds go from 00 to 59")]
    [InlineData("01:00:00:25", "Frames go from 00 to 24 at 25")]
    [InlineData("24:00:00:00", "Hours go from 00 to 23")]
    public void Wrong_timecodes_are_refused_with_a_reason(string text, string reason) =>
        Assert.Equal(reason, TimecodeParser.ParseTimecode(text, Pal).Error);

    [Fact]
    public void A_duration_may_be_exactly_24_hours_and_not_more()
    {
        Assert.True(TimecodeParser.ParseDuration("24:00:00:00", Pal).IsValid);
        Assert.Equal("At most 24:00:00:00", TimecodeParser.ParseDuration("24:00:00:01", Pal).Error);
        Assert.Equal("At most 24:00:00:00", TimecodeParser.ParseDuration("25:00:00:00", Pal).Error);
    }

    [Fact]
    public void Drop_frame_labels_are_written_with_a_semicolon_before_the_frames()
    {
        Assert.Equal("01:00:00;00", new Timecode(1, 0, 0, 0).Format(Df));
        Assert.Equal("01:00:00:00", new Timecode(1, 0, 0, 0).Format(Pal));
    }

    [Fact]
    public void The_default_span_is_ten_minutes_at_25_fps()
    {
        var defaults = new TimecoderSettings();
        var result = LtcSpans.Resolve(defaults.FrameRate, defaults.Start, defaults.LengthMode, defaults.Duration, defaults.End);

        Assert.True(result.IsValid);
        Assert.Equal(15_000, result.Span!.FrameCount);
        Assert.Equal(TimecoderSettings.DefaultEnd, result.Span.End.Format(Pal));
        Assert.Equal(TimecoderSettings.DefaultDuration, result.Span.Duration.Format(Pal));
    }

    [Fact]
    public void A_drop_frame_duration_is_counted_like_a_drop_frame_label()
    {
        var result = LtcSpans.Resolve(LtcFrameRate.Fps29_97Df, "01:00:00;00", LtcLengthMode.Duration, "00:10:00;00", null);

        Assert.Equal(17_982, result.Span!.FrameCount);
        Assert.Equal("01:09:59;29", result.Span.End.Format(Df));
        Assert.False(LtcSpans.Resolve(LtcFrameRate.Fps29_97Df, "01:00:00;00", LtcLengthMode.Duration, "00:01:00;00", null).IsValid);
    }

    [Theory]
    [InlineData("10:00:00:00", "10:00:00:00", 1, "00:00:00:01")]
    [InlineData("10:00:00:00", "10:00:01:00", 26, "00:00:01:01")]
    [InlineData("23:59:59:24", "00:00:00:00", 2, "00:00:00:02")]
    [InlineData("00:00:00:01", "00:00:00:00", 2_160_000, "24:00:00:00")]
    public void An_end_timecode_is_the_last_frame_and_may_pass_midnight(string start, string end, long frames, string duration)
    {
        var result = LtcSpans.Resolve(LtcFrameRate.Fps25, start, LtcLengthMode.End, null, end);

        Assert.Equal(frames, result.Span!.FrameCount);
        Assert.Equal(end, result.Span.End.Format(Pal));
        Assert.Equal(duration, result.Span.Duration.Format(Pal));
    }

    [Fact]
    public void Timecode_wraps_to_midnight_inside_one_file()
    {
        var span = LtcSpans.Resolve(LtcFrameRate.Fps29_97Df, "23:59:59;28", LtcLengthMode.Duration, "00:00:00;04", null).Span!;

        Assert.Equal(["23:59:59;28", "23:59:59;29", "00:00:00;00", "00:00:00;01"], Enumerable.Range(0, 4).Select(i => span.LabelAt(i).Format(Df)));
        Assert.Equal("00:00:00;01", span.End.Format(Df));
    }

    [Fact]
    public void Each_wrong_field_gets_its_own_reason()
    {
        var result = LtcSpans.Resolve(LtcFrameRate.Fps25, "00:00:60:00", LtcLengthMode.Duration, "00:00:00:00", null);

        Assert.False(result.IsValid);
        Assert.Equal("Seconds go from 00 to 59", result.StartError);
        Assert.Equal("At least 1 frame (00:00:00:01)", result.LengthError);

        var end = LtcSpans.Resolve(LtcFrameRate.Fps25, "00:00:00:00", LtcLengthMode.End, "garbage", "00:00:00:30");
        Assert.Null(end.StartError);
        Assert.Equal("Frames go from 00 to 24 at 25", end.LengthError);
    }

    [Fact]
    public void Frames_start_at_the_exact_sample_so_ten_hours_do_not_drift()
    {
        var film = LtcRateInfo.Of(LtcFrameRate.Fps23_976);
        var tenHoursOfFilm = film.FrameNumber(10, 0, 0, 0);

        // 864,000 frames * 1001/24000 s * 48000 = 1,729,728,000 samples exactly.
        Assert.Equal(1_729_728_000, film.SampleAt(tenHoursOfFilm, 48000));

        // 29.97 DF: ten hours of labels = 1,078,920 frames = 35,999.964 s (DF is exact to 3.6 ms here); at 44.1 kHz = 1,587,598,412.4 samples.
        var tenHoursDf = Df.FrameNumber(10, 0, 0, 0);
        Assert.Equal(1_078_920, tenHoursDf);
        Assert.Equal(1_587_598_412, Df.SampleAt(tenHoursDf, 44100));

        // Every frame start is the rounded exact position, never an accumulated step.
        for (var n = tenHoursDf - 1000; n <= tenHoursDf; n++)
        {
            var exact = (decimal)n * 44100 * 1001 / 30000;
            Assert.Equal((long)Math.Round(exact, MidpointRounding.AwayFromZero), Df.SampleAt(n, 44100));
        }
    }

    [Theory]
    [InlineData(LtcFrameRate.Fps25, "00:00:00:00", "00:10:00:00", "LTC_25fps_00-00-00-00_10m00s.wav")]
    [InlineData(LtcFrameRate.Fps29_97Df, "01:00:00;00", "01:00:00;00", "LTC_2997DF_01-00-00-00_1h00m00s.wav")]
    [InlineData(LtcFrameRate.Fps24, "00:00:00:00", "00:00:05:12", "LTC_24fps_00-00-00-00_00m05s12f.wav")]
    [InlineData(LtcFrameRate.Fps23_976, "10:20:30:04", "24:00:00:00", "LTC_23976fps_10-20-30-04_24h00m00s.wav")]
    [InlineData(LtcFrameRate.Fps29_97Ndf, "00:00:00:00", "00:00:00:01", "LTC_2997fps_00-00-00-00_00m00s01f.wav")]
    [InlineData(LtcFrameRate.Fps30, "00:00:00:00", "00:30:00:00", "LTC_30fps_00-00-00-00_30m00s.wav")]
    public void The_proposed_name_tells_rate_start_and_length(LtcFrameRate rate, string start, string duration, string name) =>
        Assert.Equal(name, LtcFileName.Propose(LtcSpans.Resolve(rate, start, LtcLengthMode.Duration, duration, null).Span!));

    [Theory]
    [InlineData("take", "take.wav", null)]
    [InlineData("take.WAV", "take.wav", null)]
    [InlineData("take.mp3", "take.mp3.wav", null)]
    [InlineData("a:b", "a:b.wav", "\":\" is not allowed in file names")]
    [InlineData("  ", ".wav", "The name is empty")]
    [InlineData(".wav", ".wav", "The name is empty")]
    [InlineData("NUL", "NUL.wav", "\"NUL\" is a reserved Windows name")]
    [InlineData("take.", "take..wav", "A name cannot end with a dot or a space")]
    public void A_typed_name_always_gets_wav_and_bad_characters_are_flagged(string typed, string final, string? error)
    {
        Assert.Equal(final, LtcFileName.Final(typed));
        Assert.Equal(error, LtcFileName.Validate(typed));
    }

    [Theory]
    [InlineData("00000000", 0u, null)]
    [InlineData("DEADbeef", 0xDEADBEEFu, null)]
    [InlineData("1234567", 0u, "Write 8 hex digits (0-9, A-F)")]
    [InlineData("1234567G", 0u, "Write 8 hex digits (0-9, A-F)")]
    public void User_bits_are_8_hex_digits(string text, uint value, string? error) =>
        Assert.Equal((value, error), TimecoderSettings.ParseUserBits(text));

    [Fact]
    public void Settings_keep_the_values_and_repair_damaged_ones()
    {
        var saved = new AppSettings
        {
            Timecoder = new TimecoderSettings
            {
                FrameRate = LtcFrameRate.Fps29_97Df, Start = "01:00:00;00", LengthMode = LtcLengthMode.End, End = "02:00:00;00",
                OutputFolder = @"D:\LTC", SampleRate = 96000, BitDepth = 16, Channels = 2, LevelDbfs = -12, UserBits = "0000ABCD",
            },
        };

        var read = SettingsCodec.Decode(SettingsCodec.Encode(saved)).Settings!;
        Assert.Equal(saved.Timecoder, read.Timecoder);

        var damaged = new TimecoderSettings
        {
            FrameRate = (LtcFrameRate)99, LengthMode = (LtcLengthMode)7, SampleRate = 22050, BitDepth = 32, Channels = 6, LevelDbfs = 3,
            Start = new string('1', 100),
        }.Normalized();
        Assert.Equal(LtcFrameRate.Fps25, damaged.FrameRate);
        Assert.Equal(LtcLengthMode.Duration, damaged.LengthMode);
        Assert.Equal((48000, 24, 1, -6), (damaged.SampleRate, damaged.BitDepth, damaged.Channels, damaged.LevelDbfs));
        Assert.Equal(32, damaged.Start.Length);
    }
}
