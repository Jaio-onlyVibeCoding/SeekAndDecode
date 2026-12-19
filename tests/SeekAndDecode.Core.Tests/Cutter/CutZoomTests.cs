using SeekAndDecode.Core.Cutter;

namespace SeekAndDecode.Core.Tests.Cutter;

/// <summary>The zoom of the Cutter's bar (decision M5f-10).</summary>
public class CutZoomTests
{
    [Fact]
    public void Fit_shows_the_whole_file()
    {
        Assert.Equal(new CutView(0, 600), CutZoom.Fit(600));
        Assert.False(CutZoom.IsZoomed(CutZoom.Fit(600), 600));
        Assert.True(CutZoom.IsZoomed(new CutView(0, 300), 600));
        Assert.Equal(new CutView(0, 0), CutZoom.Fit(double.NaN));
    }

    [Fact]
    public void Zooming_keeps_the_anchor_in_its_place_on_the_bar()
    {
        // The anchor at a quarter of the bar stays at a quarter
        var view = CutZoom.ZoomAt(new CutView(0, 600), 600, 150, CutZoom.ButtonFactor);

        Assert.Equal(new CutView(75, 300), view);
        Assert.Equal(new CutView(0, 600), CutZoom.ZoomAt(view, 600, 150, 1 / CutZoom.ButtonFactor));
    }

    [Fact]
    public void A_view_never_leaves_the_file_and_never_shows_less_than_a_second()
    {
        Assert.Equal(new CutView(2.5, 300), CutZoom.ZoomAt(new CutView(0, 600), 600, 5, 2));
        Assert.Equal(new CutView(299.5, 300), CutZoom.ZoomAt(new CutView(0, 600), 600, 599, 2));
        Assert.Equal(new CutView(300, 300), CutZoom.ZoomAt(new CutView(0, 600), 600, 700, 2));
        Assert.Equal(new CutView(9.5, CutZoom.MinLength), CutZoom.ZoomAt(new CutView(9, 2), 600, 10, 1000));
        Assert.Equal(new CutView(0, 600), CutZoom.ZoomAt(new CutView(100, 300), 600, 200, 0.01));
        Assert.Equal(new CutView(0, 0.5), CutZoom.Clamp(new CutView(3, 0.1), 0.5));
        Assert.Equal(new CutView(590, 10), CutZoom.Clamp(new CutView(595, 10), 600));
        Assert.Equal(new CutView(0, 10), CutZoom.ZoomAt(new CutView(0, 10), 10, 5, double.NaN));
    }

    [Fact]
    public void The_view_turns_a_page_when_the_cursor_leaves_it()
    {
        var view = new CutView(100, 10);

        Assert.Equal(view, CutZoom.Follow(view, 600, 105));
        Assert.Equal(new CutView(109.5, 10), CutZoom.Follow(view, 600, 110.5));
        Assert.Equal(new CutView(90, 10), CutZoom.Follow(view, 600, 99));
        Assert.Equal(new CutView(590, 10), CutZoom.Follow(view, 600, 600));
        Assert.Equal(new CutView(0, 10), CutZoom.Follow(view, 600, 0));
    }
}
