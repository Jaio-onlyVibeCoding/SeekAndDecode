using SeekAndDecode.Core.Theme;

namespace SeekAndDecode.Core.Tests.Theme;

public class SidebarTileGeneratorTests
{
    public static TheoryData<ulong> SeedData => [1UL, 2024UL, 77_777UL, 31_415_926UL, 5UL];

    [Fact]
    public void Same_seed_gives_the_same_tile()
    {
        var (a, b) = (SidebarTileGenerator.Generate(42), SidebarTileGenerator.Generate(42));

        Assert.Equal(a.Faces, b.Faces);
    }

    [Fact]
    public void Sequence_is_fixed_by_the_code_not_the_runtime()
    {
        // Guards the PRNG: changing it would silently change every tile and the screenshot baselines
        var rng = new SeededRandom(1);
        Assert.Equal(0x910A2DEC89025CC1UL, rng.NextUInt64());
    }

    [Fact]
    public void Seeds_give_different_rooms()
    {
        var rooms = Enumerable.Range(0, 40).Select(i => string.Join(',', SidebarTileGenerator.Generate((ulong)i).Room.Cells.Cast<RoomCell>())).ToHashSet();

        Assert.True(rooms.Count > 30, $"only {rooms.Count} different rooms out of 40 seeds");
    }

    [Theory]
    [MemberData(nameof(SeedData))]
    public void What_is_painted_last_on_a_point_is_what_a_ray_from_the_viewer_hits_first(ulong seed)
    {
        var tile = SidebarTileGenerator.Generate(seed);

        // Steps that never land exactly on an edge, where two faces are equally right
        for (var y = 0.3719; y < SidebarTile.Height; y += 0.9137)
        {
            for (var x = 0.4133; x < SidebarTile.Width; x += 0.5311)
            {
                var point = new Point2(x, y);
                TileFaceKind? painted = null;
                foreach (var face in tile.Faces)
                {
                    if (Inside(face, point))
                    {
                        painted = face.Kind switch
                        {
                            TileFaceKind.WindowOnX => TileFaceKind.FacingX,
                            TileFaceKind.WindowOnTop => TileFaceKind.Top,
                            TileFaceKind.WindowOnZ => TileFaceKind.FacingZ,
                            _ => face.Kind,
                        };
                    }
                }

                Assert.NotNull(painted); // no point of the tile is ever left empty: this is what keeps the black out
                var hit = FirstHit(tile.Room, point);
                Assert.True(hit == painted, $"at ({x:0.00}, {y:0.00}) the viewer sees {hit}, painted {painted}");
            }
        }
    }

    [Theory]
    [MemberData(nameof(SeedData))]
    public void The_world_repeats_along_the_tile_exactly_so_no_seam_can_show(ulong seed)
    {
        var room = SidebarTileGenerator.Generate(seed).Room;
        const int Side = StairRoom.Side;

        for (long x = -20; x < 20; x++)
        {
            for (long y = -20; y < 20; y += 3)
            {
                for (long z = -20; z < 20; z++)
                {
                    Assert.Equal(room.IsSolid(x, y, z), room.IsSolid(x + Side, y - Side, z));
                    Assert.Equal(room.IsSolid(x, y, z), room.IsSolid(x + Side, y, z - Side));
                }
            }
        }

        // Those two moves are the half of the tile in both directions, and the whole of its width
        Assert.Equal(new Point2(SidebarTile.Width / 2, SidebarTile.Height / 2), SidebarTile.Project(Side, -Side, 0));
        Assert.Equal(new Point2(SidebarTile.Width, 0), SidebarTile.Project(Side, 0, -Side));
    }

    [Theory]
    [MemberData(nameof(SeedData))]
    public void Stairs_climb_on_all_three_sides_of_a_room_each_with_its_own_up(ulong seed)
    {
        var cells = SidebarTileGenerator.Generate(seed).Room.Cells;
        const int Side = StairRoom.Side;

        // A flight: going one cell along its run, the stairs are one cell lower, for several steps in a row
        Assert.True(HasFlight((across, run, up) => cells[run, up, across]), "up along Y");
        Assert.True(HasFlight((across, run, up) => cells[across, run, up]), "up along Z");
        Assert.True(HasFlight((across, run, up) => cells[up, across, run]), "up along X");

        static bool HasFlight(Func<int, int, int, RoomCell> at)
        {
            for (var across = 0; across < Side; across++)
            {
                var heights = Enumerable.Range(0, Side).Select(run => Enumerable.Range(0, Side).Count(up => at(across, run, up) == RoomCell.Stair)).ToList();
                for (var start = 0; start + 5 < Side; start++)
                {
                    if (heights[start] >= 5 && Enumerable.Range(start, 4).All(i => heights[i] == heights[i + 1] + 1))
                    {
                        return true;
                    }
                }
            }

            return false;
        }
    }

    [Theory]
    [MemberData(nameof(SeedData))]
    public void There_is_one_building_with_windows_and_far_more_stairs_than_building(ulong seed)
    {
        var tile = SidebarTileGenerator.Generate(seed);
        var cells = tile.Room.Cells.Cast<RoomCell>().ToList();

        var buildings = cells.Where(c => c is RoomCell.BuildingUpY or RoomCell.BuildingUpZ or RoomCell.BuildingUpX).Distinct().ToList();
        Assert.Single(buildings);
        Assert.True(cells.Count(c => c == RoomCell.Stair) > 2 * cells.Count(c => c == buildings[0]));
        Assert.Contains(tile.Faces, f => f.Kind is TileFaceKind.WindowOnX or TileFaceKind.WindowOnTop or TileFaceKind.WindowOnZ);
    }

    [Theory]
    [MemberData(nameof(SeedData))]
    public void Every_window_lies_on_a_face_of_its_own_direction(ulong seed)
    {
        var tile = SidebarTileGenerator.Generate(seed);

        foreach (var window in tile.Faces.Where(f => f.Kind is TileFaceKind.WindowOnX or TileFaceKind.WindowOnTop or TileFaceKind.WindowOnZ))
        {
            var wallKind = window.Kind switch
            {
                TileFaceKind.WindowOnX => TileFaceKind.FacingX,
                TileFaceKind.WindowOnTop => TileFaceKind.Top,
                _ => TileFaceKind.FacingZ,
            };
            var centre = new Point2((window.A.X + window.C.X) / 2, (window.A.Y + window.C.Y) / 2);
            Assert.Contains(tile.Faces, wall => wall.Kind == wallKind && Inside(wall, centre));
        }
    }

    private static bool Inside(TileFace face, Point2 point)
    {
        var corners = new[] { face.A, face.B, face.C, face.D };
        var inside = false;
        for (int i = 0, j = corners.Length - 1; i < corners.Length; j = i++)
        {
            var (a, b) = (corners[i], corners[j]);
            if ((a.Y > point.Y) != (b.Y > point.Y) && point.X < ((b.X - a.X) * (point.Y - a.Y) / (b.Y - a.Y)) + a.X)
            {
                inside = !inside;
            }
        }

        return inside;
    }

    /// <summary>Walks from the viewer down the line of sight through a point of the tile, cell by cell, and tells which face it meets first.</summary>
    private static TileFaceKind FirstHit(StairRoom room, Point2 point)
    {
        // A point of that line with z = 0 before moving along (1, 1, 1): x - z = X, x + z - 2y = Y
        var (startX, startY, startZ) = (point.X, (point.X - point.Y) / 2, 0d);

        // Far enough up the line to be in the air, whatever the point
        var t = (4d * StairRoom.Side) - ((startX + startY + startZ) / 3);
        while (true)
        {
            var (x, y, z) = (startX + t, startY + t, startZ + t);
            var (toX, toY, toZ) = (x - Math.Floor(x), y - Math.Floor(y), z - Math.Floor(z));
            var step = Math.Min(toX, Math.Min(toY, toZ)) + 1e-9;
            var (cellX, cellY) = ((long)Math.Floor(x), (long)Math.Floor(y));
            t -= step;

            var (nextX, nextY, nextZ) = ((long)Math.Floor(startX + t), (long)Math.Floor(startY + t), (long)Math.Floor(startZ + t));
            if (room.IsSolid(nextX, nextY, nextZ))
            {
                return nextY != cellY ? TileFaceKind.Top : nextX != cellX ? TileFaceKind.FacingX : TileFaceKind.FacingZ;
            }
        }
    }
}
