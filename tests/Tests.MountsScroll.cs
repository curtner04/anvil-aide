using System;
using System.Collections.Generic;
using System.Linq;
using AnvilAide.Core;
using AnvilAide.Game;
using AnvilAide.Tasks;
using AnvilAide.Vision;

/// <summary>
/// 0.5.1: the mount scan read 35, 65 and 75 of the owner's mounts live (2026-11-25), each time "the end of the list was not confirmed". The grid repeats every
/// 152 px row and rows of look-alike Common tiles line up almost as well one row off, so the old single shift measurement gave up (and a fling past its
/// 538 px search could even lock onto the wrong row). These tests scroll a tall virtual grid built from the live tiles, with rows that are pixel for pixel
/// the same (worse than live) and random flings, and expect every mount read exactly once and the end of the list confirmed.
/// </summary>
static partial class Tests
{
    sealed class VirtualMounts
    {
        public Frame Back, Content;
        public int Offset, MaxOffset, Places, FirstTop, Current = -1;
        public int FlingLo, FlingHi, Drags;
        public Random Rng;
        public readonly Dictionary<int, int> Opened = new Dictionary<int, int>();
        int renderedAt = -1;
        Frame rendered;

        /// <summary>The panel's grid area on screen: x 132..947, y 533..1251, filled from the content at the current offset.</summary>
        public const int Left = 132, Width = 815;

        public Frame Render()
        {
            if (renderedAt == Offset) return rendered;
            var bgra = (byte[])Back.Bgra.Clone();
            for (int y = 0; y < Layout.MountGrid.Height; y++)
                Buffer.BlockCopy(Content.Bgra, (Offset + y) * Content.Width * 4, bgra, ((Layout.MountGridTop + y) * Back.Width + Left) * 4, Width * 4);
            rendered = new Frame(Back.Width, Back.Height, bgra);
            renderedAt = Offset;
            return rendered;
        }

        /// <summary>The place (0 = top left) of the tile under a screen point, or -1.</summary>
        public int PlaceAt(int x, int y)
        {
            int col = Array.FindIndex(Layout.MountColumnX, c => x >= c && x < c + Layout.MountTileSize);
            int within = y - Layout.MountGridTop + Offset - FirstTop;
            if (col < 0 || within < 0 || within % Layout.MountPitch >= Layout.MountTileSize) return -1;
            int place = within / Layout.MountPitch * 5 + col;
            return place < Places ? place : -1;
        }
    }

    /// <summary>Copies rows [y0, y0 + h) of the grid area (x 132..947) of a capture into the content at row <paramref name="at"/>.</summary>
    static void CopyRows(Frame from, int y0, int h, Frame to, int at)
    {
        for (int y = 0; y < h; y++)
            Buffer.BlockCopy(from.Bgra, ((y0 + y) * from.Width + VirtualMounts.Left) * 4, to.Bgra, (at + y) * to.Width * 4, VirtualMounts.Width * 4);
    }

    /// <summary>
    /// The live top three rows (Rare mounts, g00), then <paramref name="commonRows"/> copies of one live row of Common tiles (s03), then a last row of
    /// <paramref name="lastRow"/> tiles and the panel's white below.
    /// </summary>
    static VirtualMounts NewVirtualMounts(int commonRows, int lastRow, int flingLo, int flingHi, int seed)
    {
        Frame g00 = GameFrame("W25:g00-mounts.png"), s03 = GameFrame("W25:s03-scroll.png");
        int firstTop = Readers.MountTiles(g00).Min(t => t.Y);
        // a row band starts 20 px above its tiles' top and is one pitch tall
        const int lead = 20;
        int bandTop = Readers.MountTiles(s03).Select(t => t.Y).Where(y => y - lead >= Layout.MountGridTop && y - lead + Layout.MountPitch <= Layout.MountGridBottom).Min() - lead;
        int head = firstTop - Layout.MountGridTop + 3 * Layout.MountPitch - lead;
        int rows = commonRows + (lastRow > 0 ? 1 : 0);
        int height = head + rows * Layout.MountPitch + 160;
        var content = new Frame(VirtualMounts.Width, Math.Max(height, Layout.MountGrid.Height));
        content.Fill(content.Bounds, 255, 255, 255);
        CopyRows(g00, Layout.MountGridTop, head, content, 0);
        for (int r = 0; r < rows; r++) CopyRows(s03, bandTop, Layout.MountPitch, content, head + r * Layout.MountPitch);
        if (lastRow > 0)
        {
            int x = Layout.MountColumnX[lastRow] - 12 - VirtualMounts.Left;
            content.Fill(new Rect(x, head + commonRows * Layout.MountPitch, VirtualMounts.Width - x - 20, Layout.MountPitch), 255, 255, 255);
        }
        return new VirtualMounts
        {
            Back = g00, Content = content, MaxOffset = content.Height - Layout.MountGrid.Height, FirstTop = firstTop - Layout.MountGridTop,
            Places = 15 + commonRows * 5 + lastRow, FlingLo = flingLo, FlingHi = flingHi, Rng = new Random(seed)
        };
    }

    static CoreEnv NewVirtualMountWorld(VirtualMounts v)
    {
        var sim = new CoreSim(W25Home);
        sim.Frame("grid", () => v.Render());
        sim.LinkAt("grid", Layout.MountGrid, (x, y) =>
        {
            int place = v.PlaceAt(x, y);
            if (place < 0) return null;
            v.Current = place;
            int n;
            v.Opened[place] = v.Opened.TryGetValue(place, out n) ? n + 1 : 1;
            return "pop";
        });
        sim.OnSwipe("grid", (x1, y1, x2, y2, ms) =>
        {
            v.Drags++;
            v.Offset = y1 > y2 ? Math.Min(v.MaxOffset, v.Offset + v.Rng.Next(v.FlingLo, v.FlingHi + 1)) : Math.Max(0, v.Offset - 700);
            return "grid";
        });
        sim.Link("grid", Catalog.Mounts.Close, W25Home);
        sim.Frame("pop", GameFrame("W25:mi02.png"));
        sim.Link("pop", Catalog.MountInfo.Close, "grid");
        sim.Link(W25Home, Catalog.Home.Mount, "grid");
        CoreEnv env = NewCore(sim, false);
        env.Ctx.Knowledge.OwnCard = PetCardFor();
        return env;
    }

    /// <summary>The popup of the place last opened: every place a different mount (its substat tells it apart), place 0 the equipped one.</summary>
    static PetInfoInfo VirtualMountPopup(VirtualMounts v)
    {
        var card = new PetCard { Rarity = v.Current < 15 ? "Rare" : "Common", Name = "Lily Pad", Damage = 20000, Health = 150000, Equipped = v.Current == 0 };
        card.Stats["Critical Chance"] = 1 + v.Current * 0.01;
        card.Stats["Health"] = 5;
        return new PetInfoInfo { Pet = card, RemoveButton = v.Current == 0, EquipButton = v.Current != 0 };
    }

    [TestGroup("MountsScroll")]
    static void MountsScrollTests()
    {
        if (GameOcr() == null) { Check(true, "No OCR engine: the Mounts scroll runs are skipped"); return; }

        // the virtual grid itself: its tiles are found where the places are, and a page of look-alike rows is not a clear move
        {
            VirtualMounts v = NewVirtualMounts(20, 3, 200, 300, 1);
            v.Offset = 900;
            Frame a = v.Render();
            List<Rect> tiles = Readers.MountTiles(a);
            Check(tiles.Count >= 15 && tiles.All(t => v.PlaceAt(t.X + 50, t.Y + 50) >= 0), "virtual grid: every tile found is a place (" + tiles.Count + " tiles)");
            v.Offset = 1150;
            GridShift s = Readers.MountGridShifts(a, v.Render());
            Check(s != null && !s.Clear && s.Candidates.Any(c => c.Shift == 250) && s.Candidates.Count >= 2, "virtual grid: 250 px over identical rows is one of several row aliases (" + s + ")");
        }

        // full scans: the drag's new reach and the live reach of the old drag (327..498 px), several flings each, and lists of different lengths
        var runs = new[] { (rows: 22, last: 3, lo: 200, hi: 300), (rows: 22, last: 0, lo: 200, hi: 300), (rows: 30, last: 1, lo: 327, hi: 498), (rows: 5, last: 4, lo: 180, hi: 520) };
        foreach (var run in runs)
            for (int seed = 1; seed <= 3; seed++)
            {
                VirtualMounts v = NewVirtualMounts(run.rows, run.last, run.lo, run.hi, seed);
                CoreEnv env = NewVirtualMountWorld(v);
                var task = new MountTask();
                task.ReadPopup = (ctx, f) => VirtualMountPopup(v);
                TaskOutcome o = task.Run(env.Ctx);
                PetInventory inv = env.Ctx.Knowledge.Mounts;
                string name = "virtual " + v.Places + " mounts, flings " + run.lo + ".." + run.hi + ", seed " + seed;
                var read = inv == null ? new List<int>() : inv.Pets.Select(p => (int)Math.Round((p.Stat("Critical Chance") - 1) * 100)).ToList();
                bool every = read.Count == v.Places && read.Distinct().Count() == v.Places && read.All(p => p >= 0 && p < v.Places);
                Check(o.Status == TaskStatus.Done && inv != null && every && inv.Complete && inv.Unread == 0,
                    name + ": every mount read once and the end confirmed (" + o.Status + ": " + o.Summary + "; read " + read.Count + ", distinct " + read.Distinct().Count()
                    + (inv == null ? "" : ", complete " + inv.Complete + ", " + inv.Note) + ")");
                int extra = v.Opened.Values.Sum() - v.Places;
                Check(v.Opened.Count == v.Places && extra <= v.Drags, name + ": every place opened, at most one extra popup per drag (" + v.Opened.Count + " places, " + extra + " extra, " + v.Drags + " drags)");
                Check(inv != null && inv.EquippedPets().Count == 1, name + ": the equipped mount is known");
                TasksSafe(name, env);
            }
    }
}
