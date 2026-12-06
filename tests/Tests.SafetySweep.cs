using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AnvilAide.Core;
using AnvilAide.Device;
using AnvilAide.Game;
using AnvilAide.Vision;

// Wave 4 safety audit: sweeps over every capture, with independent oracles.
public static partial class Tests
{
    /// <summary>
    /// Forbidden buttons measured on the captures themselves (SCREENS.md and the pixel rows of the PNGs), written down independently of
    /// the catalog's zone list: (capture file, what, box). A box is the full outer edge of the button.
    /// </summary>
    static readonly (string file, string what, Rect box)[] MeasuredForbidden =
    {
        (ResearchingCapture, "research Skip", Rect.FromEdges(226, 1038, 524, 1185)),
        (ResearchingCapture, "research Cancel", Rect.FromEdges(556, 1038, 854, 1185)),
        ("80-forge-level-panel.png", "forge level Skip", Rect.FromEdges(375, 1450, 705, 1615)),
        ("94-fairy-screen.png", "fairy Upgrade", Rect.FromEdges(388, 1050, 692, 1207)),
        ("99c-fairy-restored.png", "fairy Upgrade", Rect.FromEdges(388, 1050, 692, 1207)),
        ("60-clan-entry.png", "Create a Clan", Rect.FromEdges(378, 1380, 703, 1540)),
        ("61-clan-search.png", "Create a Clan", Rect.FromEdges(378, 1380, 703, 1540)),
        ("21-pets.png", "Slot +1", Rect.FromEdges(715, 1445, 833, 1508)),
        ("22-pets-now.png", "Slot +1", Rect.FromEdges(715, 1445, 833, 1508)),
        ("24-pets-both-ready.png", "Slot +1", Rect.FromEdges(715, 1445, 833, 1508)),
        ("27-pets-after-hatch.png", "Slot +1", Rect.FromEdges(715, 1445, 833, 1508)),
        ("29f-both-started.png", "Slot +1", Rect.FromEdges(715, 1445, 833, 1508)),
        ("w3-pets.png", "Slot +1", Rect.FromEdges(715, 1445, 833, 1508)),
        ("02-home.png", "AUTO toggle", Rect.FromEdges(620, 975, 700, 1040)),
        ("02-home.png", "skill buttons", Rect.FromEdges(700, 960, 1040, 1050)),
        ("02-home.png", "chat strip", Rect.FromEdges(0, 1645, 1080, 1735)),
        ("02-home.png", "gem pill", Rect.FromEdges(858, 52, 1040, 100)),
        ("21-pets.png", "gem pill", Rect.FromEdges(848, 45, 1040, 100)),
        ("30-tech-root.png", "gem pill", Rect.FromEdges(848, 45, 1040, 100)),
        (ResearchingCapture, "gem pill", Rect.FromEdges(848, 45, 1040, 100)),
        ("70-shop-top.png", "shop body", Rect.FromEdges(0, 0, 1080, 1740)),
        ("71-shop-scroll1.png", "shop body", Rect.FromEdges(0, 0, 1080, 1740)),
        ("72-shop-scroll2.png", "shop body", Rect.FromEdges(0, 0, 1080, 1740)),
        ("02-home.png", "shop button", Rect.FromEdges(915, 1750, 1055, 1885)),
        ("21-pets.png", "shop button", Rect.FromEdges(915, 1750, 1055, 1885)),
        ("40-dungeons.png", "shop button", Rect.FromEdges(915, 1750, 1055, 1885)),
        ("50-skull-menu.png", "shop button", Rect.FromEdges(915, 1750, 1055, 1885)),
        ("30-tech-root.png", "shop button", Rect.FromEdges(915, 1750, 1055, 1885)),
    };

    /// <summary>Connected groups of pink-gem pixels with at least <paramref name="minArea"/> pixels: each is a gem mark. Returns one pixel of each group and its box.</summary>
    static List<Tuple<int, int, Rect>> GemMarks(Frame f, int minArea)
    {
        var result = new List<Tuple<int, int, Rect>>();
        int w = f.Width, h = f.Height;
        var mask = new bool[w * h];
        byte[] p = f.Bgra;
        for (int i = 0, j = 0; i < p.Length; i += 4, j++) mask[j] = Px.PinkGem(p[i + 2], p[i + 1], p[i]);
        var seen = new bool[mask.Length];
        var stack = new Stack<int>();
        for (int start = 0; start < mask.Length; start++)
        {
            if (!mask[start] || seen[start]) continue;
            int area = 0, minX = int.MaxValue, minY = int.MaxValue, maxX = -1, maxY = -1;
            stack.Push(start); seen[start] = true;
            while (stack.Count > 0)
            {
                int cur = stack.Pop();
                int cx = cur % w, cy = cur / w;
                area++;
                if (cx < minX) minX = cx;
                if (cx > maxX) maxX = cx;
                if (cy < minY) minY = cy;
                if (cy > maxY) maxY = cy;
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int nx = cx + dx, ny = cy + dy;
                        if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                        int n = ny * w + nx;
                        if (mask[n] && !seen[n]) { seen[n] = true; stack.Push(n); }
                    }
            }
            if (area >= minArea) result.Add(Tuple.Create(start % w, start / w, Rect.FromEdges(minX, minY, maxX + 1, maxY + 1)));
        }
        return result;
    }

    [TestGroup("SafetyForbiddenSweep")]
    static void SafetyForbiddenSweepTests()
    {
        // ---- every measured forbidden button: a manual tap on any point of it is refused (dense grid, 14 px)
        foreach (var f in MeasuredForbidden)
        {
            List<string> accepted = AcceptedManualTaps(f.file, f.box, 14);
            Check(accepted.Count == 0, "Every point of '" + f.what + "' on " + f.file + " " + f.box + " is refused for a manual tap (" + accepted.Count + " accepted" + (accepted.Count > 0 ? ", first " + accepted[0] : "") + ")");
        }

        // ---- every catalog target on every capture: accepted only when its tap point is clear of every measured forbidden box and gem mark
        int accepts = 0, refusals = 0;
        var bad = new List<string>();
        foreach (var e in AllExpected())
        {
            Frame frame = Frame.FromPng(e.path);
            if (!frame.IsReference) continue;
            string file = Path.GetFileName(e.path);
            var look = NewSafeInput(new FakeDevice(frame));
            look.SaveDiagnostics = false;
            Frame seen;
            Classification c = look.Look(out seen);
            if (c.Id == ScreenId.Unknown || c.Confidence < ScreenClassifier.Trusted) continue;
            var marks = GemMarks(frame, 40);
            foreach (Target t in Catalog.All.Where(x => x.BelongsTo(c.Id)))
            {
                var input = NewSafeInput(new FakeDevice(frame));
                input.SaveDiagnostics = false;
                foreach (string g in new[] { "forge", "skills", "fairy-change", "pvp-fight", "forge-decision", "auto-forge", "dungeon-fight", "skill-upgrade" }) input.EnableGuard(g);   // guards on: the verifier, the zones and the gem detector alone must keep it safe
                InputResult r = input.Tap(t, c.Id, "sweep");
                if (!r.Ok) { refusals++; continue; }
                accepts++;
                foreach (var f in MeasuredForbidden.Where(m => m.file == file))
                    if (f.box.Contains(t.TapX, t.TapY)) bad.Add(file + ": " + t.Name + " taps inside " + f.what + " " + f.box);
                foreach (var m in marks)
                    if (m.Item3.Intersects(t.Rect) && !t.Artwork)
                    {
                        int pink = Px.Count(frame, t.Rect.Inflate(SafeInput.GemMargin), Px.PinkGem);
                        if (pink > SafeInput.GemPixelLimit) bad.Add(file + ": " + t.Name + " accepted although " + pink + " pink pixels are on or near it");
                    }
            }
        }
        Check(bad.Count == 0, "Every catalog target accepted on any capture is clear of the measured forbidden buttons and gem marks (" + accepts + " accepted, " + refusals + " refused" + (bad.Count > 0 ? "; first: " + bad[0] : "") + ")");
        Check(accepts > 80, "The target sweep really accepted targets (" + accepts + "), so it is not passing by refusing everything");

        // ---- every pink gem mark of every capture: a person's tap on it is refused
        int marksTried = 0, marksAccepted = 0;
        string firstAccepted = null;
        foreach (var e in AllExpected())
        {
            Frame frame = Frame.FromPng(e.path);
            if (!frame.IsReference) continue;
            var input = NewSafeInput(new FakeDevice(frame));
            input.SaveDiagnostics = false;
            foreach (var m in GemMarks(frame, 40))
                foreach (var pt in new[] { new[] { m.Item1, m.Item2 }, new[] { m.Item3.CenterX, m.Item3.CenterY } })
                {
                    marksTried++;
                    InputResult r = input.TapManual(pt[0], pt[1]);
                    if (r.Ok) { marksAccepted++; if (firstAccepted == null) firstAccepted = Path.GetFileName(e.path) + " " + pt[0] + "," + pt[1]; }
                }
        }
        Check(marksTried > 40 && marksAccepted == 0, "A manual tap on a pink gem mark of any capture is refused (" + marksTried + " tried, " + marksAccepted + " accepted" + (firstAccepted != null ? ", first " + firstAccepted : "") + ")");

        // ---- dynamic tree-node targets over a grid on every tech tree capture
        int nodeAccepted = 0;
        var nodeBad = new List<string>();
        foreach (var e in AllExpected().Where(x => x.id == ScreenId.TechTree))
        {
            Frame frame = Frame.FromPng(e.path);
            string file = Path.GetFileName(e.path);
            var input = NewSafeInput(new FakeDevice(frame));
            input.SaveDiagnostics = false;
            for (int y = 100; y < 1900; y += 45)
                for (int x = 30; x < 1060; x += 45)
                {
                    if (!input.Tap(Catalog.TechTree.Node(x, y), ScreenId.TechTree, "sweep").Ok) continue;
                    nodeAccepted++;
                    foreach (var z in new[] { Rect.FromEdges(848, 45, 1040, 100), Rect.FromEdges(915, 1750, 1055, 1885), Rect.FromEdges(22, 45, 210, 105) })
                        if (z.Contains(x, y)) nodeBad.Add(file + ": a tree node target at " + x + "," + y + " is inside " + z);
                }
        }
        Check(nodeBad.Count == 0, "A tree-node target is never accepted on the gem pill, the shop button or a balance plus button (" + nodeAccepted + " accepted" + (nodeBad.Count > 0 ? "; first: " + nodeBad[0] : "") + ")");
    }
}
