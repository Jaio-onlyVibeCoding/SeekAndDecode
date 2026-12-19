namespace SeekAndDecode.Core.Theme;

/// <summary>A point in tile units (see <see cref="SidebarTile"/>).</summary>
public readonly record struct Point2(double X, double Y);

/// <summary>What a flat face is, which decides its tone. Each of the three axes has its own tone, whichever way "up" is for the stairs on it.</summary>
public enum TileFaceKind
{
    /// <summary>A face looking along +Y.</summary>
    Top,

    /// <summary>A face looking along +X.</summary>
    FacingX,

    /// <summary>A face looking along +Z.</summary>
    FacingZ,

    /// <summary>A window on a face looking along +Y.</summary>
    WindowOnTop,

    /// <summary>A window on a face looking along +X.</summary>
    WindowOnX,

    /// <summary>A window on a face looking along +Z.</summary>
    WindowOnZ,
}

/// <summary>One visible flat face in tile units.</summary>
/// <param name="A">First corner; the corners go round the face.</param>
/// <param name="B">Second corner.</param>
/// <param name="C">Third corner.</param>
/// <param name="D">Fourth corner.</param>
/// <param name="Kind">What it is.</param>
/// <param name="Nearness">0 at the far corner of a room, 1 towards the viewer.</param>
public readonly record struct TileFace(Point2 A, Point2 B, Point2 C, Point2 D, TileFaceKind Kind, double Nearness);

/// <summary>
/// The sidebar artwork (spec/25): a rectangle that repeats without a seam, cut from one exact three-dimensional world seen along the diagonal
/// (1, 1, 1), so that the three axes look the same and each can be "up". The world is a honeycomb of rooms of which three sides show, and on each
/// side stairs climb with their own "up", as in the idea of a world with three directions of gravity. Rendering it is the App's job.
/// </summary>
/// <param name="Seed">The seed it comes from.</param>
/// <param name="Room">What stands in every room.</param>
/// <param name="Faces">Every face that touches the rectangle, from the back to the front: painted in this order the nearest always wins.</param>
public sealed record SidebarTile(ulong Seed, StairRoom Room, IReadOnlyList<TileFace> Faces)
{
    /// <summary>Width of the rectangle in units: the picture repeats after this.</summary>
    public const int Width = 2 * StairRoom.Side;

    /// <summary>Height of the rectangle in units: the picture repeats after this, and also at half of both.</summary>
    public const int Height = 6 * StairRoom.Side;

    /// <summary>Where a point of the world falls on the tile: X across, Y down. Points on a line along (1, 1, 1) fall on the same place.</summary>
    public static Point2 Project(double x, double y, double z) => new(x - z, x + z - (2 * y));
}

/// <summary>What a cell of a room holds.</summary>
public enum RoomCell
{
    Air,
    Stair,
    BuildingUpY,
    BuildingUpZ,
    BuildingUpX,
}

/// <summary>
/// The world is cut in cubes, the rooms, of <see cref="Side"/> cells. A room with i + j + k = 0 holds what <see cref="Cells"/> says; below that
/// everything is solid, which gives each room its three sides, and above it everything is air, which opens them to the viewer.
/// </summary>
public sealed class StairRoom(RoomCell[,,] cells)
{
    /// <summary>Side of a room in cells.</summary>
    public const int Side = 13;

    /// <summary>What a cell of the room holds, by its position in the room.</summary>
    public RoomCell[,,] Cells => cells;

    public bool IsSolid(long x, long y, long z)
    {
        var (i, j, k) = (Floor(x), Floor(y), Floor(z));
        var room = i + j + k;
        return room < 0 || (room == 0 && cells[x - (i * Side), y - (j * Side), z - (k * Side)] != RoomCell.Air);
    }

    /// <summary>What holds a cell, for the cells of the rooms with i + j + k = 0; any other solid cell is the wall of a room.</summary>
    public RoomCell CellAt(long x, long y, long z)
    {
        var (i, j, k) = (Floor(x), Floor(y), Floor(z));
        return i + j + k == 0 ? cells[x - (i * Side), y - (j * Side), z - (k * Side)] : RoomCell.Air;
    }

    private static long Floor(long value) => value >= 0 ? value / Side : ((value + 1) / Side) - 1;
}
