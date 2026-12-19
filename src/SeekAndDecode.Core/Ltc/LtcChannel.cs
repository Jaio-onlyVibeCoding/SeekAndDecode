namespace SeekAndDecode.Core.Ltc;

/// <summary>Which audio the timecode reader listens to (decision M5d2-1): channel 1, channel 2, or both summed. A mono stream is read as it is.</summary>
public enum LtcChannel
{
    Left,
    Right,
    Mix,
}
