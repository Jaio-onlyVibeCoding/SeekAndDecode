using SeekAndDecode.Core.Frames;
using SeekAndDecode.Core.Listing;

namespace SeekAndDecode.Core.Tests.Frames;

public class FrameViewerTextsTests
{
    [Fact]
    public void Video_and_image_rows_can_be_inspected_audio_cannot()
    {
        Assert.True(FrameViewerTexts.Row(MediaKind.Video).IsEnabled);
        Assert.True(FrameViewerTexts.Row(MediaKind.Image).IsEnabled);
        Assert.Equal(new(false, FrameViewerTexts.NoPictureTip), FrameViewerTexts.Row(MediaKind.Audio));
    }

    [Fact]
    public void The_toolbar_compares_exactly_two_picture_files()
    {
        Assert.True(FrameViewerTexts.CompareChecked([MediaKind.Video, MediaKind.Image]).IsEnabled);
        Assert.False(FrameViewerTexts.CompareChecked([MediaKind.Video]).IsEnabled);
        Assert.Equal(FrameViewerTexts.CheckTwoTip, FrameViewerTexts.CompareChecked([MediaKind.Video, MediaKind.Audio]).Tip);
    }

    [Theory]
    [InlineData(150, null, 2400, null, "F 150/2400")]
    [InlineData(null, 150, null, 2400, "F ~150/~2400")]
    [InlineData(3, null, null, 2400, "F 3/~2400")]
    [InlineData(2000, null, 1234567, null, "F 2000/1234567")]
    [InlineData(3, null, null, null, "F 3")]
    [InlineData(null, null, null, null, "F -")]
    public void The_frame_label_marks_what_is_not_confirmed(int? number, int? estimated, int? total, int? estimatedTotal, string expected)
    {
        Assert.Equal(expected, FrameViewerTexts.FrameLabel(number, estimated, total, estimatedTotal));
    }

    [Fact]
    public void Index_progress_frame_rates_and_scaling_are_described()
    {
        Assert.Equal("Counting frames: 1234 of ~5000", FrameViewerTexts.IndexProgress(1234, 5000));
        Assert.Equal("Counting frames: 12", FrameViewerTexts.IndexProgress(12, null));
        Assert.Null(FrameViewerTexts.FrameRateWarning(25, 25));
        Assert.Null(FrameViewerTexts.FrameRateWarning(null, 30));
        Assert.Equal("Different frame rates: A 25 fps, B 29.97 fps. Navigation stays by frame number.", FrameViewerTexts.FrameRateWarning(25, 29.97002997));
        Assert.Null(FrameViewerTexts.ScaledNotice(new PixelSize(160, 90), new PixelSize(160, 90)));
        Assert.Equal("B scaled from 90x160", FrameViewerTexts.ScaledNotice(new PixelSize(160, 90), new PixelSize(90, 160)));
    }
}
