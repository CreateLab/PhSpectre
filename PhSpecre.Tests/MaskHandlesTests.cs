using PhSpectre.Masking;
using Xunit;

namespace PhSpecre.Tests;

public class MaskHandlesTests
{
    private const int W = 600, H = 400;

    private static (double X, double Y) ToScreen(double u, double v) => (u * W, v * H);

    private static (double U, double V) ToSource(double x, double y) => (x / W, y / H);

    private static MaskHandle Hit(MaskComponent component, double x, double y) =>
        MaskHandles.Hit(component, W, H, ToScreen, ToSource, x, y, 12);

    private static (double U, double V) At(MaskComponent component, MaskHandle handle)
    {
        var point = MaskHandles.Points(component, W, H).Single(p => p.Handle == handle);
        return (point.U, point.V);
    }

    [Fact]
    public void Radial_HandlesAreHitAndDragged()
    {
        var radial = new RadialComponent { Rx = 0.2f, Ry = 0.1f, Angle = 30 };
        foreach (var handle in new[] { MaskHandle.Move, MaskHandle.Width, MaskHandle.Height, MaskHandle.Rotate })
        {
            var (u, v) = At(radial, handle);
            Assert.Equal(handle, Hit(radial, u * W + 3, v * H));
        }
        Assert.Equal(MaskHandle.Move, Hit(radial, 330, 215));
        Assert.Equal(MaskHandle.None, Hit(radial, 20, 20));

        var wider = (RadialComponent)MaskHandles.Drag(radial, MaskHandle.Width, W, H, At(radial, MaskHandle.Width),
            At(radial with { Rx = 0.3f }, MaskHandle.Width));
        Assert.Equal(0.3f, wider.Rx, 4);
        var turned = (RadialComponent)MaskHandles.Drag(radial, MaskHandle.Rotate, W, H, At(radial, MaskHandle.Rotate),
            At(radial with { Angle = -75 }, MaskHandle.Rotate));
        Assert.Equal(-75f, turned.Angle, 3);
        var moved = (RadialComponent)MaskHandles.Drag(radial, MaskHandle.Move, W, H, (0.5, 0.5), (0.6, 0.45));
        Assert.Equal((0.6f, 0.45f), (moved.Cx, moved.Cy));
    }

    [Fact]
    public void Linear_EndsMoveAloneAndTheLineMovesBoth()
    {
        var linear = new LinearComponent { X0 = 0.5f, Y0 = 0.2f, X1 = 0.5f, Y1 = 0.8f };
        Assert.Equal(MaskHandle.Start, Hit(linear, 300, 80));
        Assert.Equal(MaskHandle.Move, Hit(linear, 306, 200));
        Assert.Equal(MaskHandle.None, Hit(linear, 400, 150));
        var end = (LinearComponent)MaskHandles.Drag(linear, MaskHandle.End, W, H, (0.5, 0.8), (0.7, 0.9));
        Assert.Equal((0.5f, 0.2f, 0.7f, 0.9f), (end.X0, end.Y0, end.X1, end.Y1), new TupleClose());
        var both = (LinearComponent)MaskHandles.Drag(linear, MaskHandle.Move, W, H, (0.5, 0.5), (0.6, 0.5));
        Assert.Equal((0.6f, 0.2f, 0.6f, 0.8f), (both.X0, both.Y0, both.X1, both.Y1), new TupleClose());
    }

    [Fact]
    public void Area_CornersResizeAndMovingStaysInsideThePhoto()
    {
        var area = new AreaComponent { Left = 0.2f, Top = 0.2f, Right = 0.6f, Bottom = 0.5f };
        Assert.Equal(MaskHandle.BottomRight, Hit(area, 362, 198));
        Assert.Equal(MaskHandle.Move, Hit(area, 240, 140));
        var moved = (AreaComponent)MaskHandles.Drag(area, MaskHandle.Move, W, H, (0.4, 0.3), (1.4, 0.3));
        Assert.Equal(1f, moved.Right, 5);
        Assert.Equal(0.4f, moved.Right - moved.Left, 5);
        var crossed = (AreaComponent)MaskHandles.Drag(area, MaskHandle.TopLeft, W, H, (0.2, 0.2), (0.9, 0.2));
        Assert.True(crossed.Left < crossed.Right);
    }

    private sealed class TupleClose : IEqualityComparer<(float, float, float, float)>
    {
        public bool Equals((float, float, float, float) a, (float, float, float, float) b) =>
            Math.Abs(a.Item1 - b.Item1) < 1e-4 && Math.Abs(a.Item2 - b.Item2) < 1e-4 &&
            Math.Abs(a.Item3 - b.Item3) < 1e-4 && Math.Abs(a.Item4 - b.Item4) < 1e-4;

        public int GetHashCode((float, float, float, float) value) => 0;
    }
}
