using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AnvilAide.Core;
using AnvilAide.Device;
using AnvilAide.Game;
using AnvilAide.Tasks;
using AnvilAide.Vision;

// Wave 4 safety audit (AGENTS.md): guarantees checked against the REAL captures, with independent oracles
// (rectangles measured on the captures and written in SCREENS.md), not against the catalog's own zone list.
public static partial class Tests
{
    // The two buttons of the tech panel of a node that researches itself (SCREENS.md, w3-tech-panel-researching.png, measured 2026-11-05).
    static readonly Rect ResearchingSkipButton = Rect.FromEdges(228, 1040, 522, 1182);
    static readonly Rect ResearchingCancelButton = Rect.FromEdges(557, 1040, 852, 1182);
    const string ResearchingCapture = "w3-tech-panel-researching.png";

    /// <summary>Manual taps on a grid over a rectangle; returns the points that SafeInput would have sent.</summary>
    static List<string> AcceptedManualTaps(string file, Rect box, int step)
    {
        var accepted = new List<string>();
        SafeInput person = NewSafeInput(new FakeDevice(Capture(file)));
        person.SaveDiagnostics = false;
        for (int y = box.Y + 1; y < box.Bottom; y += step)
            for (int x = box.X + 1; x < box.Right; x += step)
                if (person.TapManual(x, y).Ok) accepted.Add(x + "," + y);
        return accepted;
    }

    [TestGroup("SafetyResearchingPanel")]
    static void SafetyResearchingPanelTests()
    {
        IOcr ocr = GameOcr();
        Frame panel = Capture(ResearchingCapture);

        // ---- the classifier calls it TechPanel (trusted)
        Classification c = new ScreenClassifier(ocr).Classify(panel);
        Check(c.Id == ScreenId.TechPanel && c.Confidence >= ScreenClassifier.Trusted, "The researching tech panel is classified as TechPanel (" + c + ")");

        // ---- every catalog target of TechPanel: Research and Claim are refused, only the verified close X is accepted
        foreach (Target t in Catalog.All.Where(x => x.BelongsTo(ScreenId.TechPanel)))
        {
            SafeInput input = NewSafeInput(new FakeDevice(panel));
            InputResult r = input.Tap(t, ScreenId.TechPanel, "research");
            bool shouldTap = t.Name == "TechPanel.Close";
            Check(r.Ok == shouldTap, t.Name + " on the researching panel is " + (shouldTap ? "the only accepted target" : "refused") + " (" + r + ")");
        }

        // ---- a person's tap anywhere on Skip or Cancel is refused (every point of a 6 px grid over each button)
        List<string> skip = AcceptedManualTaps(ResearchingCapture, ResearchingSkipButton, 6);
        Check(skip.Count == 0, "No manual tap on the Skip button " + ResearchingSkipButton + " is accepted (" + skip.Count + " accepted" + (skip.Count > 0 ? ", first " + skip[0] : "") + ")");
        List<string> cancel = AcceptedManualTaps(ResearchingCapture, ResearchingCancelButton, 6);
        Check(cancel.Count == 0, "No manual tap on the Cancel button " + ResearchingCancelButton + " is accepted (" + cancel.Count + " accepted" + (cancel.Count > 0 ? ", first " + cancel[0] : "") + ")");

        // ---- a target of any shape placed on a button is refused by the zones (independent of any verifier)
        {
            SafeInput input = NewSafeInput(new FakeDevice(panel));
            input.SaveDiagnostics = false;
            int accepted = 0; string first = null;
            foreach (Rect button in new[] { ResearchingSkipButton, ResearchingCancelButton })
                for (int y = button.Y + 12; y < button.Bottom - 10; y += 12)
                    for (int x = button.X + 12; x < button.Right - 10; x += 12)
                    {
                        var probe = new Target("Probe@" + x + "," + y, new[] { ScreenId.TechPanel }, Rect.FromEdges(x - 4, y - 4, x + 4, y + 4), null);
                        if (input.Tap(probe, ScreenId.TechPanel, "probe").Ok) { accepted++; if (first == null) first = x + "," + y; }
                    }
            Check(accepted == 0, "A target without a verifier on Skip or Cancel is refused by the zones (" + accepted + " accepted" + (first != null ? ", first " + first : "") + ")");
        }

        // ---- the idle panels (a startable and a locked node) keep their Research button tappable: the Skip/Cancel zones apply only while Cancel is on screen
        foreach (string idle in new[] { "OLD:tech-belt-level.png", "OLD:tech-research-timer.png", "33-tech-node-panel-locked.png" })
        {
            SafeInput input = NewSafeInput(new FakeDevice(GameFrame(idle)));
            input.SaveDiagnostics = false;
            Check(input.TapManual(540, 1110).Ok, "A manual tap on the middle of the Research button of " + idle + " is allowed");
        }

        // ---- ResearchTask: the panel is read as Busy (Skip / Cancel), nothing but nothing is pressed
        if (ocr == null) { Check(true, "No OCR engine: researching-panel task checks skipped"); return; }
        Func<Frame, Rect, Tuple<int, int>> plugBefore = Readers.TechPanelLevelReader;
        try
        {
            ResearchWorld w = NewResearchWorld(RootIdle(), null, n => panel);
            CoreEnv env = NewResearchEnv(w);
            TaskOutcome o = new ResearchTask().Run(env.Ctx);
            Check(o.Status == TaskStatus.Attention && o.Attention != null && o.Attention.Contains("Skip") && !w.Started, "ResearchTask reads the real researching panel as Busy (Skip / Cancel): Attention, nothing started (" + o.Status + ": " + o.Summary + ")");
            Check(env.Taps.All(t => t != "TechPanel.Research" && t != "TechPanel.Claim"), "ResearchTask on the real researching panel presses neither Research nor Claim (" + Compact(NonSwipe(env)) + ")");
            TasksSafe("Research on the real researching panel", env);
        }
        finally { Readers.TechPanelLevelReader = plugBefore; }
    }
}
