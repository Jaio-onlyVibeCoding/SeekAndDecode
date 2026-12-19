using SeekAndDecode.Core.Collections;
using SeekAndDecode.Core.Ltc;

namespace SeekAndDecode.Core.Queue;

/// <summary>
/// A Timecoder job (spec/58): writes <see cref="FrameCount"/> frames of LTC from <see cref="StartFrame"/> as a Broadcast WAV at
/// <see cref="OutputPath"/>. Immutable; it reads no file.
/// </summary>
public sealed record TimecodeJob(
    LtcFrameRate FrameRate,
    long StartFrame,
    long FrameCount,
    WaveFormat Format,
    int LevelDbfs,
    uint UserBits,
    string OutputPath,
    bool MayReplaceOutput = false) : IRenderJob
{
    public const string Originator = "Seek and Decode";

    public JobKind Kind => JobKind.Timecode;

    public EquatableArray<string> InputPaths => default;

    public LtcSpan Span => new(LtcRateInfo.Of(FrameRate), StartFrame, FrameCount);

    /// <summary>Real seconds of timecode, for the estimated time.</summary>
    public double? WorkSeconds
    {
        get
        {
            var rate = LtcRateInfo.Of(FrameRate);
            return (double)FrameCount * rate.Denominator / rate.Numerator;
        }
    }

    /// <summary>Samples per channel in the file.</summary>
    public long SampleFrames => LtcRateInfo.Of(FrameRate).SampleAt(FrameCount, Format.SampleRate);

    /// <summary>The file layout (RF64 above the 32-bit size, or above <paramref name="rf64Above"/> in tests).</summary>
    public BroadcastWaveLayout Layout(long rf64Above = uint.MaxValue) => BroadcastWaveLayout.For(Format, SampleFrames, rf64Above);

    /// <summary>
    /// The bext values (spec/58): TimeReference = the start as samples since midnight in real time (the exact 1001 rate for 23.976 and 29.97),
    /// Description "LTC 25 01:00:00:00".
    /// </summary>
    public BextInfo Bext(DateTime created)
    {
        var rate = LtcRateInfo.Of(FrameRate);
        return new BextInfo($"LTC {rate.Label} {rate.LabelOf(StartFrame).Format(rate)}", Originator, "", created, rate.SampleAt(StartFrame, Format.SampleRate));
    }
}
