namespace SeekAndDecode.Core.Theme;

/// <summary>
/// Designs the room of the sidebar tile (spec/25) and lists its visible faces from the back to the front. Pure and deterministic. Each of the three
/// sides of a room gets flights of stairs that climb with that side as their ground; only one side has a building, so that stairs are what shows.
/// </summary>
public static class SidebarTileGenerator
{
    private const int Side = StairRoom.Side;

    /// <summary>Width of a flight in cells.</summary>
    private const int FlightWidth = 3;

    /// <summary>Length of the landing at the top of a flight.</summary>
    private const int LandingLength = 2;

    /// <summary>Side of the building in cells.</summary>
    private const int BuildingSide = 5;

    /// <summary>A window on every other cell, across and along the height of a building.</summary>
    private const int WindowEvery = 2;

    private const double WindowAcross = 0.2;

    private const double WindowAlong = 0.12;

    /// <summary>How far from the far corner of a room faces reach the brightest tone.</summary>
    private const double BrightestAt = 1.5 * Side;

    /// <summary>The axes of a side of the room: its "run", its "up" and its "band" as X, Y and Z of the world.</summary>
    private static readonly (int Run, int Up, int Band, RoomCell Building)[] Sides =
    [
        (0, 1, 2, RoomCell.BuildingUpY),
        (1, 2, 0, RoomCell.BuildingUpZ),
        (2, 0, 1, RoomCell.BuildingUpX),
    ];

    public static SidebarTile Generate(ulong seed)
    {
        var random = new SeededRandom(seed);
        var cells = new RoomCell[Side, Side, Side];
        var buildingSide = random.Next(0, Sides.Length);
        for (var side = 0; side < Sides.Length; side++)
        {
            AddStairs(cells, Sides[side], side == buildingSide, random);
            if (side == buildingSide)
            {
                AddBuilding(cells, Sides[side], random);
            }
        }

        var room = new StairRoom(cells);
        return new SidebarTile(seed, room, BuildFaces(room));
    }

    /// <summary>
    /// Flights spread over a side, from its outer edges towards its middle, each ending on a landing: they climb away from the viewer, so their
    /// risers show. A side without a building has a third flight in place of it.
    /// </summary>
    private static void AddStairs(RoomCell[,,] cells, (int Run, int Up, int Band, RoomCell Building) side, bool hasBuilding, SeededRandom random)
    {
        var high = random.Next(7, 9);
        AddFlightAlongRun(cells, side, high, Side - 1 - high, random.Next(8, Side - FlightWidth));

        var other = random.Next(6, 8);
        AddFlightAlongBand(cells, side, other, random.Next(1, 3), random.Next(8, Side - FlightWidth));

        if (!hasBuilding)
        {
            AddFlightAlongRun(cells, side, random.Next(4, 6), random.Next(1, 3), random.Next(2, 5));
        }
    }

    /// <summary>A flight whose steps go down towards high "run", from a landing just before <paramref name="firstRun"/>.</summary>
    private static void AddFlightAlongRun(RoomCell[,,] cells, (int Run, int Up, int Band, RoomCell Building) side, int steps, int firstRun, int band)
    {
        for (var across = band; across < band + FlightWidth; across++)
        {
            for (var run = Math.Max(firstRun - LandingLength, 0); run < firstRun + steps; run++)
            {
                var height = steps - Math.Max(run - firstRun, 0);
                for (var up = 0; up < height; up++)
                {
                    Set(cells, side, run, up, across, RoomCell.Stair);
                }
            }
        }
    }

    /// <summary>The same as a flight along "run", with "band" and "run" changing places.</summary>
    private static void AddFlightAlongBand(RoomCell[,,] cells, (int Run, int Up, int Band, RoomCell Building) side, int steps, int firstBand, int run)
    {
        for (var across = run; across < run + FlightWidth; across++)
        {
            for (var band = Math.Max(firstBand - LandingLength, 0); band < firstBand + steps; band++)
            {
                var height = steps - Math.Max(band - firstBand, 0);
                for (var up = 0; up < height; up++)
                {
                    Set(cells, side, across, up, band, RoomCell.Stair);
                }
            }
        }
    }

    /// <summary>One building, near the far corner of its side, where no flight goes.</summary>
    private static void AddBuilding(RoomCell[,,] cells, (int Run, int Up, int Band, RoomCell Building) side, SeededRandom random)
    {
        var height = random.Next(7, 10);
        var start = random.Next(1, 3);
        for (var run = start; run < start + BuildingSide; run++)
        {
            for (var across = start; across < start + BuildingSide; across++)
            {
                for (var up = 0; up < height; up++)
                {
                    Set(cells, side, run, up, across, side.Building);
                }
            }
        }
    }

    private static void Set(RoomCell[,,] cells, (int Run, int Up, int Band, RoomCell Building) side, int run, int up, int band, RoomCell value)
    {
        Span<int> position = stackalloc int[3];
        position[side.Run] = run;
        position[side.Up] = up;
        position[side.Band] = band;
        cells[position[0], position[1], position[2]] = value;
    }

    private static List<TileFace> BuildFaces(StairRoom room)
    {
        var faces = new List<(long Sum, TileFace Face)>();
        for (var i = -5; i <= 5; i++)
        {
            for (var j = -5; j <= 5; j++)
            {
                AddRoom(room, i, j, -i - j, faces);
            }
        }

        // Cells on the same plane across the line of sight never cover each other; one nearer on it covers one farther
        return [.. faces.OrderBy(f => f.Sum).Select(f => f.Face)];
    }

    private static void AddRoom(StairRoom room, int i, int j, int k, List<(long Sum, TileFace Face)> faces)
    {
        var (originX, originY, originZ) = (i * (long)Side, j * (long)Side, k * (long)Side);
        var corner = SidebarTile.Project(originX, originY, originZ);
        if (corner.X < -2 * Side || corner.X > SidebarTile.Width + (2 * Side) || corner.Y < -3 * Side || corner.Y > SidebarTile.Height + (3 * Side))
        {
            return;
        }

        for (var x = originX; x < originX + Side; x++)
        {
            for (var y = originY; y < originY + Side; y++)
            {
                for (var z = originZ; z < originZ + Side; z++)
                {
                    if (room.IsSolid(x, y, z))
                    {
                        // What stands against the side of the next room towards the viewer, all air
                        AddIfOpen(room, x, y, z, 0, faces);
                        AddIfOpen(room, x, y, z, 1, faces);
                        AddIfOpen(room, x, y, z, 2, faces);
                    }
                    else
                    {
                        AddBehind(room, x - 1, y, z, 0, faces);
                        AddBehind(room, x, y - 1, z, 1, faces);
                        AddBehind(room, x, y, z - 1, 2, faces);
                    }
                }
            }
        }
    }

    private static void AddIfOpen(StairRoom room, long x, long y, long z, int axis, List<(long Sum, TileFace Face)> faces)
    {
        var (nextX, nextY, nextZ) = (axis == 0 ? x + 1 : x, axis == 1 ? y + 1 : y, axis == 2 ? z + 1 : z);
        if (RoomOf(nextX) + RoomOf(nextY) + RoomOf(nextZ) > 0)
        {
            AddFace(room, x, y, z, axis, faces);
        }
    }

    private static void AddBehind(StairRoom room, long x, long y, long z, int axis, List<(long Sum, TileFace Face)> faces)
    {
        if (room.IsSolid(x, y, z))
        {
            AddFace(room, x, y, z, axis, faces);
        }
    }

    private static long RoomOf(long value) => value >= 0 ? value / Side : ((value + 1) / Side) - 1;

    /// <summary>The face of a solid cell on its positive side along an axis, and a window on it if it is the wall of a building.</summary>
    private static void AddFace(StairRoom room, long x, long y, long z, int axis, List<(long Sum, TileFace Face)> faces)
    {
        var sum = x + y + z;
        var nearness = Math.Clamp(sum / BrightestAt, 0, 1);
        var kind = axis switch { 0 => TileFaceKind.FacingX, 1 => TileFaceKind.Top, _ => TileFaceKind.FacingZ };
        AddQuad(faces, sum, kind, nearness, x, y, z, axis, 0, 0);

        var cell = room.CellAt(x, y, z);
        if (cell is RoomCell.Air or RoomCell.Stair)
        {
            return;
        }

        var up = cell switch { RoomCell.BuildingUpY => 1, RoomCell.BuildingUpZ => 2, _ => 0 };
        if (axis == up)
        {
            return; // its roof
        }

        Span<long> position = [x, y, z];
        var across = 3 - axis - up;
        if (Modulo(position[up]) % WindowEvery == 1 && Modulo(position[across]) % WindowEvery == 1)
        {
            var window = axis switch { 0 => TileFaceKind.WindowOnX, 1 => TileFaceKind.WindowOnTop, _ => TileFaceKind.WindowOnZ };
            var (marginAcross, marginUp) = (WindowAcross, WindowAlong);
            AddQuad(faces, sum, window, nearness, x, y, z, axis, across == 0 || (across == 1 && axis == 0) ? marginAcross : marginUp, across == 0 || (across == 1 && axis == 0) ? marginUp : marginAcross);
        }
    }

    private static long Modulo(long value) => ((value % Side) + Side) % Side;

    /// <summary>A rectangle on the positive side of a cell along an axis, inset by the two margins along the other two axes in their order.</summary>
    private static void AddQuad(List<(long Sum, TileFace Face)> faces, long sum, TileFaceKind kind, double nearness, long x, long y, long z, int axis, double firstMargin, double secondMargin)
    {
        var (first, second) = axis switch { 0 => (1, 2), 1 => (0, 2), _ => (0, 1) };
        Span<double> low = [x, y, z];
        Span<double> high = [x + 1d, y + 1d, z + 1d];
        var plane = high[axis];
        low[axis] = plane;
        low[first] += firstMargin;
        high[first] -= firstMargin;
        low[second] += secondMargin;
        high[second] -= secondMargin;

        Point2 Corner(double a, double b, ReadOnlySpan<int> axes)
        {
            Span<double> p = [0, 0, 0];
            p[axis] = plane;
            p[axes[0]] = a;
            p[axes[1]] = b;
            return SidebarTile.Project(p[0], p[1], p[2]);
        }

        var (l0, l1, h0, h1) = (low[first], low[second], high[first], high[second]);
        int[] axesPair = [first, second];
        var (pa, pb, pc, pd) = (Corner(l0, l1, axesPair), Corner(h0, l1, axesPair), Corner(h0, h1, axesPair), Corner(l0, h1, axesPair));
        if (Math.Max(Math.Max(pa.X, pb.X), Math.Max(pc.X, pd.X)) < 0
            || Math.Min(Math.Min(pa.X, pb.X), Math.Min(pc.X, pd.X)) > SidebarTile.Width
            || Math.Max(Math.Max(pa.Y, pb.Y), Math.Max(pc.Y, pd.Y)) < 0
            || Math.Min(Math.Min(pa.Y, pb.Y), Math.Min(pc.Y, pd.Y)) > SidebarTile.Height)
        {
            return;
        }

        faces.Add((sum, new TileFace(pa, pb, pc, pd, kind, nearness)));
    }
}
