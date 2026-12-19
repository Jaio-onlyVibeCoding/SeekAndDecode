namespace SeekAndDecode.Core.Ltc;

/// <summary>The frame rates of the Timecoder (spec/58). 23.976 counts 24 frames a second, the 29.97 rates count 30.</summary>
public enum LtcFrameRate
{
    Fps23_976,
    Fps24,
    Fps25,
    Fps29_97Ndf,
    Fps29_97Df,
    Fps30,
}

/// <summary>
/// What a <see cref="LtcFrameRate"/> means: the exact rational rate (<see cref="Numerator"/> / <see cref="Denominator"/> frames a second),
/// the frames counted per timecode second and drop-frame counting. Frame numbers here count frames since 00:00:00:00.
/// </summary>
public sealed record LtcRateInfo(LtcFrameRate Rate, string Label, string NameToken, int Numerator, int Denominator, int FramesPerSecond, bool DropFrame)
{
    private static readonly LtcRateInfo[] All =
    [
        new(LtcFrameRate.Fps23_976, "23.976", "23976fps", 24000, 1001, 24, false),
        new(LtcFrameRate.Fps24, "24", "24fps", 24, 1, 24, false),
        new(LtcFrameRate.Fps25, "25", "25fps", 25, 1, 25, false),
        new(LtcFrameRate.Fps29_97Ndf, "29.97 NDF", "2997fps", 30000, 1001, 30, false),
        new(LtcFrameRate.Fps29_97Df, "29.97 DF", "2997DF", 30000, 1001, 30, true),
        new(LtcFrameRate.Fps30, "30", "30fps", 30, 1, 30, false),
    ];

    /// <summary>Drop-frame skips this many frame numbers at the start of a minute.</summary>
    private const int DroppedPerMinute = 2;

    public static IReadOnlyList<LtcRateInfo> Rates => All;

    public static LtcRateInfo Of(LtcFrameRate rate) => Array.Find(All, r => r.Rate == rate) ?? All[2];

    /// <summary>Frames in 24 hours of timecode (2,589,408 at 29.97 DF).</summary>
    public long FramesPerDay => FrameNumber(24, 0, 0, 0);

    /// <summary>
    /// The frame number of a timecode label, since 00:00:00:00; hours may be 24 (the end of the day). The label is not checked: see
    /// <see cref="IsDroppedLabel"/>.
    /// </summary>
    public long FrameNumber(int hours, int minutes, int seconds, int frames)
    {
        long totalMinutes = (hours * 60L) + minutes;
        var plain = (((totalMinutes * 60) + seconds) * FramesPerSecond) + frames;
        return DropFrame ? plain - (DroppedPerMinute * (totalMinutes - (totalMinutes / 10))) : plain;
    }

    /// <summary>True for a drop-frame label that never exists: frames 00 and 01 of a minute that is not a multiple of 10.</summary>
    public bool IsDroppedLabel(int minutes, int seconds, int frames) =>
        DropFrame && seconds == 0 && frames < DroppedPerMinute && minutes % 10 != 0;

    /// <summary>The label of a frame number (taken modulo 24 hours, so the count wraps at midnight).</summary>
    public Timecode LabelOf(long frameNumber)
    {
        var day = FramesPerDay;
        var n = ((frameNumber % day) + day) % day;
        if (DropFrame)
        {
            // 17982 frames in ten minutes: the first minute keeps all 1800, the nine others 1798.
            const long tenMinutes = (600 * 30) - (9 * DroppedPerMinute);
            const long oneMinute = (60 * 30) - DroppedPerMinute;
            var tens = n / tenMinutes;
            var rest = n % tenMinutes;
            n += 9 * DroppedPerMinute * tens;
            if (rest >= DroppedPerMinute)
            {
                n += DroppedPerMinute * ((rest - DroppedPerMinute) / oneMinute);
            }
        }

        var fps = FramesPerSecond;
        return new Timecode((int)(n / (fps * 3600L)), (int)(n / (fps * 60L) % 60), (int)(n / fps % 60), (int)(n % fps));
    }

    /// <summary>
    /// The first sample of frame <paramref name="frameNumber"/>: round(n * sampleRate * den / num) with the exact rate, so there is no drift
    /// after hours (spec/58). Also the length of n frames in samples.
    /// </summary>
    public long SampleAt(long frameNumber, int sampleRate)
    {
        var numerator = (Int128)frameNumber * sampleRate * Denominator;
        return (long)(((numerator * 2) + Numerator) / (2 * (Int128)Numerator));
    }
}
