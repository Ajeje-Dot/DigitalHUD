using System.Diagnostics;
using Brutal.ImGuiApi;
using Brutal.Numerics;
using HarmonyLib;
using Torpedia;
using Torpedia.Rendering;
using Torpedia.Ui;

namespace DigitalHUD;

#pragma warning disable CS9191 // "ref" fits every version of the ImGui library, whether it asks for "in" or for "ref".

/// <summary>
/// The minimap as a screen of small lit blocks, with a scale of the depth beside it. What it shows is what the game's own
/// picture shows: the ground and the other vessels where they were explored, brighter where they are in sight now.
/// </summary>
/// <remarks>Moving the picture and steering the camera with it stay with the game, which only gets a narrower picture.</remarks>
internal static class MinimapDisplay
{
    internal static readonly PanelSwitch Switch = new("minimap");

    private const float BLOCK = 3.6f;
    private const float SCALE_ROOM = 34f;
    private const float FRAME = 4f;

    /// <summary>A block is rock when this much of it is: a little over half, or narrow caves would close.</summary>
    private const float ROCK_SHARE = 0.62f;

    private const double WRECK_SECONDS = 1.0;
    private const int TIMED_FRAMES = 300;

    private static readonly int[] Steps = [5, 10, 20, 25, 50, 100, 200, 250, 500, 1000];

    private enum Ground : byte { Water, Rock, Edge, Wreck, Mouth }

    private enum Look : byte { None, SeenWater, Rock, SeenRock, Edge, SeenEdge, Wreck, SeenWreck, Mouth, SeenMouth }

    private static float4 _full;
    private static Ground[] _terrain = [], _ground = [];
    private static int _columns, _rows, _build = -1, _mouthsBuild = -1, _mouthCount;
    private static List<(int X, int Y)> _mouths = [];

    /// <summary>The way into a cave. Amber is used for nothing else on the map.</summary>
    private const uint MOUTH_INK = 0xFF38A6FFu;
    private static float _metres;
    private static double _wrecksAt;
    private static long _ticks;
    private static int _frames;

    /// <summary>Leaves room for the frame and the scale. The view that the game keeps for the mouse is made from this.</summary>
    [HarmonyPatch(typeof(MiniMapView), nameof(MiniMapView.Draw))]
    internal static class Room
    {
        private static void Prefix(ref float4 rect)
        {
            _full = rect;
            if (!Switch.On)
            {
                return;
            }
            float scale = UiMetrics.UiScale;
            float frame = MathF.Round(FRAME * scale);
            float4 inner = new(rect.X + frame, rect.Y + frame, rect.Z - frame - MathF.Round(SCALE_ROOM * scale), rect.W - frame);
            if (inner.Z - inner.X > 50f && inner.W - inner.Y > 30f)
            {
                rect = inner;
            }
        }
    }

    [HarmonyPatch(typeof(MiniMapView), "Paint")]
    internal static class Picture
    {
        /// <returns>True to let the game draw its picture.</returns>
        private static bool Prefix(ImDrawListPtr drawList, in MiniMapView view, in MiniMapSnapshot snapshot, float2 camMin, float2 camMax, float scale)
        {
            if (!Switch.On)
            {
                return true;
            }
            long start = Stopwatch.GetTimestamp();
            // Another mod can zoom in: blocks never get finer than the game's own map.
            int block = Math.Max(Math.Max(3, (int)MathF.Round(BLOCK * scale)), (int)MathF.Ceiling(view.PixelsPerMetre * view.Extents.TexelMetres));
            try
            {
                Prepare(in view, snapshot.BuildVersion, block);
            }
            catch (Exception exception)
            {
                Switch.Fail("read the map", exception);
                return true;
            }
            try
            {
                Paint(drawList, in view, in snapshot, camMin, camMax, scale, block);
            }
            catch (Exception exception)
            {
                Switch.Fail("draw the map", exception);
            }
            Time(Stopwatch.GetTimestamp() - start, block);
            return false;
        }
    }

    /// <summary>Turns the ground of the whole level into blocks, once for each level, and marks the other vessels every second.</summary>
    private static void Prepare(in MiniMapView view, int build, int block)
    {
        MiniMapExtents extents = view.Extents;
        float metres = block / view.PixelsPerMetre;
        bool fresh = build != _build || metres != _metres;
        if (fresh)
        {
            MiniMapRaster raster = MiniMapTextureBuilder.Raster;
            _columns = Math.Max(1, (int)MathF.Ceiling(raster.Width * extents.TexelMetres / metres));
            _rows = Math.Max(1, (int)MathF.Ceiling(extents.Depth / metres));
            _terrain = Terrain(raster.Coverage, raster.Stride, raster.Width, raster.Height, metres / extents.TexelMetres, _columns, _rows);
            if (_mouthsBuild != build)
            {
                _mouths = Mouths();
                _mouthsBuild = build;
            }
            MarkMouths(in extents, metres);
            _ground = new Ground[_terrain.Length];
            _metres = metres;
            _build = build;
            _ticks = 0;
            _frames = 0;
        }
        double now = GameTime.UnscaledElapsedTime;
        if (fresh || now - _wrecksAt >= WRECK_SECONDS || now < _wrecksAt)
        {
            _wrecksAt = now;
            _terrain.CopyTo(_ground, 0);
            MarkVessels(in extents);
        }
    }

    internal static byte[] Solid(ReadOnlySpan<byte> coverage, int stride, int width, int height, float texels, int columns, int rows)
    {
        byte[] solid = new byte[columns * rows];
        for (int row = 0; row < rows; row++)
        {
            int y0 = Math.Min(height - 1, (int)(row * texels)), y1 = Math.Clamp((int)((row + 1) * texels), y0 + 1, height);
            for (int column = 0; column < columns; column++)
            {
                int x0 = Math.Min(width - 1, (int)(column * texels)), x1 = Math.Clamp((int)((column + 1) * texels), x0 + 1, width);
                int sum = 0;
                for (int y = y0; y < y1; y++)
                {
                    foreach (byte part in coverage.Slice(y * stride + x0, x1 - x0))
                    {
                        sum += part;
                    }
                }
                solid[row * columns + column] = (byte)(sum >= (y1 - y0) * (x1 - x0) * 255 * ROCK_SHARE ? 1 : 0);
            }
        }
        return solid;
    }

    private static Ground[] Terrain(ReadOnlySpan<byte> coverage, int stride, int width, int height, float texels, int columns, int rows)
    {
        byte[] solid = Solid(coverage, stride, width, height, texels, columns, rows);
        Ground[] ground = new Ground[solid.Length];
        for (int i = 0; i < solid.Length; i++)
        {
            if (solid[i] == 0)
            {
                continue;
            }
            int column = i % columns;
            bool edge = i < columns || solid[i - columns] == 0
                || (i + columns < solid.Length && solid[i + columns] == 0)
                || (column > 0 && solid[i - 1] == 0)
                || (column < columns - 1 && solid[i + 1] == 0);
            ground[i] = edge ? Ground.Edge : Ground.Rock;
        }
        return ground;
    }

    /// <summary>Without them the map is still good, so a failure here only goes to the log.</summary>
    private static List<(int X, int Y)> Mouths()
    {
        try
        {
            return CaveMouths.Find(TerrainManager.Instance, out _mouthCount);
        }
        catch (Exception exception)
        {
            _mouthCount = 0;
            Readings.Log?.Invoke($"[hud] minimap: could not look for cave entrances: {exception.GetType().Name}: {exception.Message}");
            return [];
        }
    }

    /// <summary>Each entrance takes the block that it is in, however narrow it is, and the open block below.</summary>
    private static void MarkMouths(in MiniMapExtents extents, float metres)
    {
        foreach ((int x, int y) in _mouths)
        {
            int column = (int)MathF.Floor((x + 0.5f - extents.TexelOriginX) / metres);
            int row = (int)MathF.Floor((extents.SurfaceY - y - 0.5f) / metres);
            if (column < 0 || column >= _columns || row < 0 || row >= _rows)
            {
                continue;
            }
            int at = row * _columns + column;
            _terrain[at] = Ground.Mouth;
            if (row + 1 < _rows && _terrain[at + _columns] == Ground.Water)
            {
                _terrain[at + _columns] = Ground.Mouth;
            }
        }
    }

    /// <summary>Every hull piece that is not the player's, as the game's picture has them: wrecks, bases, other vessels.</summary>
    private static void MarkVessels(in MiniMapExtents extents)
    {
        foreach (GridBase vessel in GridBaseHandler.AllGridBases)
        {
            if (vessel is null || vessel == GameManager.PlayerSubmarine)
            {
                continue;
            }
            float2 origin = vessel.Transform.Position;
            foreach (Hull piece in vessel.HullPieces)
            {
                LocalGridCoord at = piece.LocalGridCoord;
                int column = (int)MathF.Floor((origin.X + at.X + 0.5f - extents.TexelOriginX) / _metres);
                int row = (int)MathF.Floor((extents.SurfaceY - origin.Y - at.Y - 0.5f) / _metres);
                if (column >= 0 && column < _columns && row >= 0 && row < _rows)
                {
                    _ground[row * _columns + column] = Ground.Wreck;
                }
            }
        }
    }

    private static void Paint(ImDrawListPtr draw, in MiniMapView view, in MiniMapSnapshot snapshot, float2 camMin, float2 camMax, float scale, int block)
    {
        DialPaint paint = DialPaint.Current;
        Display screen = new(draw, _full, scale, in paint);
        uint face = Display.Solid(paint.Face);
        MiniMapExtents extents = view.Extents;
        MiniMapRaster raster = MiniMapTextureBuilder.Raster;
        // Blocks belong to places in the world, so they slide with the map instead of changing shape.
        float originX = MathF.Round(view.WorldToView(new float2(extents.TexelOriginX, extents.SurfaceY)).X);
        float originY = MathF.Round(view.SurfaceScreenY);
        int x0 = Math.Max(0, (int)MathF.Floor((view.ViewMin.X - originX) / block)), x1 = Math.Min(_columns, (int)MathF.Ceiling((view.ViewMax.X - originX) / block));
        int y0 = Math.Max(0, (int)MathF.Floor((view.ViewMin.Y - originY) / block)), y1 = Math.Min(_rows, (int)MathF.Ceiling((view.ViewMax.Y - originY) / block));
        float gap = MathF.Max(1f, MathF.Round(block * 0.22f));
        float dot = MathF.Max(1f, MathF.Round(scale));
        float dotIn = MathF.Round((block - gap - dot) * 0.5f);
        uint dots = Display.Faded(paint.Paint, 0.16f);
        Explore(raster, _metres / extents.TexelMetres, x0, y0, x1, y1);

        float2 clipMin = view.ViewMin, clipMax = view.ViewMax;
        ImDrawListExtensions.PushClipRect(draw, ref clipMin, ref clipMax, true);
        try
        {
            for (int row = y0; row < y1; row++)
            {
                float top = originY + row * block;
                int from = x0;
                Look run = Look.None;
                for (int column = x0; column <= x1; column++)
                {
                    Look look = Look.None;
                    if (column < x1)
                    {
                        int at = (row - _seenRow) * _seenColumns + column - _seenColumn;
                        look = LookOf(at, row * _columns + column);
                        if (look == Look.None && _seen[at] == UNSEEN)
                        {
                            if ((column + row) % 4 == 0 && row % 2 == 0)
                            {
                                float left = originX + column * block + dotIn;
                                Segments.Box(draw, left, top + dotIn, left + dot, top + dotIn + dot, dots);
                            }
                        }
                    }
                    if (look != run)
                    {
                        if (run != Look.None)
                        {
                            Segments.Box(draw, originX + from * block, top, originX + column * block, top + block, InkOf(run, paint.Paint, in screen));
                        }
                        from = column;
                        run = look;
                    }
                }
            }
            // Neighbours of the same kind were drawn as one bar: dark lines across everything part them into blocks.
            for (int column = x0; column <= x1; column++)
            {
                float right = originX + column * block;
                Segments.Box(draw, right - gap, view.ViewMin.Y, right, view.ViewMax.Y, face);
            }
            for (int row = y0; row <= y1; row++)
            {
                float bottom = originY + row * block;
                Segments.Box(draw, view.ViewMin.X, bottom - gap, view.ViewMax.X, bottom, face);
            }
            float line = MathF.Max(1f, MathF.Round(scale));
            Segments.Box(draw, view.ViewMin.X, originY - line, view.ViewMax.X, originY, Display.ReferenceInk);
            Pings(draw, in view, scale);
            Camera(draw, in view, camMin, camMax, scale, screen.White);
            if (snapshot.HasVessel)
            {
                Display.Vessel(draw, view.WorldToView(snapshot.VesselPosition), 6f * scale, screen.White);
            }
        }
        finally
        {
            ImDrawListExtensions.PopClipRect(draw);
        }
        Depths(draw, in view, in screen, scale);
    }

    private const byte UNSEEN = 0, EXPLORED = 1, IN_SIGHT = 2;

    // What the player has seen of each block on the map, one block wider on every side: of anything, and of its rock.
    private static byte[] _seen = [], _seenRock = [];
    private static int _seenColumn, _seenRow, _seenColumns;
    private static (int, int, int, int, int, float) _seenPlace;
    private static double _seenAt;
    private const double SEEN_SECONDS = 0.15;

    /// <summary>
    /// Looks at every piece of the block, not only at its middle: a block can be many metres high, and only the skin of
    /// the seabed is ever seen, so the middle is often dark while the ground is in plain sight.
    /// </summary>
    private static void Explore(MiniMapRaster raster, float texels, int x0, int y0, int x1, int y1)
    {
        // The same blocks as a moment ago: what was seen of them is still good.
        double now = GameTime.UnscaledElapsedTime;
        (int, int, int, int, int, float) place = (x0, y0, x1, y1, _build, _metres);
        if (place == _seenPlace && now >= _seenAt && now - _seenAt < SEEN_SECONDS)
        {
            return;
        }
        _seenPlace = place;
        _seenAt = now;
        _seenColumn = x0 - 1;
        _seenRow = y0 - 1;
        _seenColumns = Math.Max(0, x1 - x0) + 2;
        int count = _seenColumns * (Math.Max(0, y1 - y0) + 2);
        if (_seen.Length < count)
        {
            _seen = new byte[count];
            _seenRock = new byte[count];
        }
        Array.Clear(_seen, 0, count);
        Array.Clear(_seenRock, 0, count);
        ReadOnlySpan<byte> coverage = raster.Coverage;
        for (int row = Math.Max(0, y0 - 1); row < Math.Min(_rows, y1 + 1); row++)
        {
            int top = Math.Min(raster.Height - 1, (int)(row * texels)), bottom = Math.Clamp((int)MathF.Ceiling((row + 1) * texels), top + 1, raster.Height);
            for (int column = Math.Max(0, x0 - 1); column < Math.Min(_columns, x1 + 1); column++)
            {
                int left = Math.Min(raster.Width - 1, (int)(column * texels)), right = Math.Clamp((int)MathF.Ceiling((column + 1) * texels), left + 1, raster.Width);
                byte any = UNSEEN, rock = UNSEEN;
                // The game keeps what was seen in pairs of texels: each pair is asked for once.
                for (int y = top; y < bottom; y = (y | 1) + 1)
                {
                    for (int x = left; x < right; x = (x | 1) + 1)
                    {
                        byte fog = raster.MaskAtGrid(x, y);
                        byte seen = fog == MiniMapRaster.MASK_UNSEEN ? UNSEEN : fog == MiniMapRaster.MASK_SEEN ? IN_SIGHT : EXPLORED;
                        any = Math.Max(any, seen);
                        if (seen > rock && HasRock(coverage, raster.Stride, x, y, Math.Min(right, (x | 1) + 1), Math.Min(bottom, (y | 1) + 1)))
                        {
                            rock = seen;
                        }
                    }
                }
                int at = (row - _seenRow) * _seenColumns + column - _seenColumn;
                _seen[at] = any;
                _seenRock[at] = rock;
            }
        }
    }

    private static bool HasRock(ReadOnlySpan<byte> coverage, int stride, int x0, int y0, int x1, int y1)
    {
        for (int y = y0; y < y1; y++)
        {
            for (int x = x0; x < x1; x++)
            {
                if (coverage[y * stride + x] >= 128)
                {
                    return true;
                }
            }
        }
        return false;
    }

    /// <param name="at">The block among the explored ones.</param>
    /// <param name="cell">The same block in the level.</param>
    private static Look LookOf(int at, int cell)
    {
        Ground ground = _ground[cell];
        byte seen = _seen[at];
        if (ground is Ground.Rock or Ground.Edge)
        {
            byte rock = _seenRock[at];
            if (ground == Ground.Edge)
            {
                // The ground that was seen can lie just over the border, in a block that is mostly water: this one draws it.
                rock = Math.Max(rock, Beside(at - _seenColumns, cell - _columns, cell >= _columns));
                rock = Math.Max(rock, Beside(at + _seenColumns, cell + _columns, cell + _columns < _ground.Length));
                rock = Math.Max(rock, Beside(at - 1, cell - 1, cell % _columns > 0));
                rock = Math.Max(rock, Beside(at + 1, cell + 1, cell % _columns < _columns - 1));
            }
            if (rock == UNSEEN)
            {
                return seen == IN_SIGHT ? Look.SeenWater : Look.None;
            }
            return ground == Ground.Rock ? rock == IN_SIGHT ? Look.SeenRock : Look.Rock : rock == IN_SIGHT ? Look.SeenEdge : Look.Edge;
        }
        if (seen == UNSEEN)
        {
            return Look.None;
        }
        bool now = seen == IN_SIGHT;
        return ground switch
        {
            Ground.Wreck => now ? Look.SeenWreck : Look.Wreck,
            Ground.Mouth => now ? Look.SeenMouth : Look.Mouth,
            _ => now ? Look.SeenWater : Look.None
        };

        static byte Beside(int at, int cell, bool inside) => inside && _ground[cell] == Ground.Water ? _seenRock[at] : UNSEEN;
    }

    private static uint InkOf(Look look, uint paint, in Display screen) => look switch
    {
        Look.SeenWater => Display.Faded(Display.ReferenceInk, 0.11f),
        Look.Rock => Display.Faded(paint, 0.15f),
        Look.SeenRock => Display.Faded(paint, 0.30f),
        Look.Edge => Display.Faded(paint, 0.50f),
        Look.SeenEdge => Display.Faded(paint, 0.95f),
        Look.Wreck => Display.Faded(screen.White, 0.50f),
        // Brighter than old rock: finding the way back to a cave is what it is for.
        Look.Mouth => Display.Faded(MOUTH_INK, 0.75f),
        Look.SeenMouth => MOUTH_INK,
        _ => screen.White
    };

    private static void Pings(ImDrawListPtr draw, in MiniMapView view, float scale)
    {
        foreach (PingInfo ping in MiniMap.PingsView)
        {
            float2 at = view.WorldToView(ping.Position);
            ImColor8 ink = HudTokens.PingMarker;
            ImDrawListExtensions.AddCircle(draw, ref at, MiniMap.Instance.PingRadius * scale, ink, 0, MiniMap.Instance.PingThickness * scale);
        }
    }

    /// <summary>What the game's camera sees, as four corners.</summary>
    private static void Camera(ImDrawListPtr draw, in MiniMapView view, float2 camMin, float2 camMax, float scale, uint ink)
    {
        float2 a = view.WorldToView(new float2(camMin.X, camMax.Y)), b = view.WorldToView(new float2(camMax.X, camMin.Y));
        float thick = MathF.Max(1f, MathF.Round(scale));
        float left = MathF.Round(a.X), top = MathF.Round(a.Y), right = MathF.Round(b.X), bottom = MathF.Round(b.Y);
        float armX = MathF.Min(MathF.Round(7f * scale), (right - left) / 3f), armY = MathF.Min(MathF.Round(7f * scale), (bottom - top) / 3f);
        uint faded = Display.Faded(ink, 0.8f);
        foreach (float y in (ReadOnlySpan<float>)[top, bottom - thick])
        {
            Segments.Box(draw, left, y, left + armX, y + thick, faded);
            Segments.Box(draw, right - armX, y, right, y + thick, faded);
        }
        foreach (float x in (ReadOnlySpan<float>)[left, right - thick])
        {
            Segments.Box(draw, x, top + thick, x + thick, top + armY, faded);
            Segments.Box(draw, x, bottom - armY, x + thick, bottom - thick, faded);
        }
    }

    private static void Depths(ImDrawListPtr draw, in MiniMapView view, in Display screen, float scale)
    {
        float left = view.ViewMax.X, tick = MathF.Max(1f, MathF.Round(scale)), digits = 8f * scale;
        screen.Down(left);
        int step = StepFor(view.PixelsPerMetre, 20f * scale);
        for (int metres = 0; metres <= view.Extents.Depth; metres += step)
        {
            float y = MathF.Round(view.SurfaceScreenY + metres * view.PixelsPerMetre);
            if (y < screen.Top + 1f || y > screen.Bottom - 1f)
            {
                continue;
            }
            Segments.Box(draw, left, y - tick, left + screen.Px(4f), y, Display.ReferenceInk);
            string text = Display.Whole(metres);
            float top = Math.Clamp(y - digits * 0.5f, screen.Top + screen.Px(3f), screen.Bottom - digits - screen.Px(3f));
            Segments.Draw(draw, screen.Right - screen.Px(4f) - Segments.Width(text, digits), top, digits, text, Display.ReferenceInk, 0u);
        }
    }

    /// <summary>The smallest round number of metres whose marks are not too close.</summary>
    internal static int StepFor(float pixelsPerMetre, float room)
    {
        foreach (int step in Steps)
        {
            if (step * pixelsPerMetre >= room)
            {
                return step;
            }
        }
        return Steps[^1];
    }

    /// <summary>One log line for each level, with how long the map takes to draw.</summary>
    private static void Time(long ticks, int block)
    {
        _ticks += ticks;
        if (++_frames == TIMED_FRAMES)
        {
            Readings.Log?.Invoke($"[hud] minimap: blocks of {block} px = {_metres:F1} m, level {_columns} x {_rows} blocks, {_ground.Count(ground => ground == Ground.Wreck)} of other vessels, {_mouthCount} cave entrances, drawn in {Stopwatch.GetElapsedTime(0, _ticks).TotalMilliseconds / TIMED_FRAMES:F2} ms a frame.");
        }
    }
}
