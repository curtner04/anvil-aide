using System;
using System.IO;
using AnvilAide.Game;
using AnvilAide.Vision;

// Live captures of 2026-11-05 afternoon (research\live-w5). Home's forge timer "5h 50m" was read by Windows OCR as "sh 50m", and the
// duration finder dropped the garbled first word and kept "50m": a 5h 50m upgrade looked like 50 minutes.
public static partial class Tests
{
    [TestGroup("ForgeLiveW5")]
    static void ForgeLiveW5Tests()
    {
        // the strict timer parse, with and without OCR
        TimeSpan t;
        Check(Readers.TryTimerText("sh 50m", out t) && t == new TimeSpan(5, 50, 0), "'sh 50m' is 5h 50m, not 50 minutes (" + t + ")");
        Check(Readers.TryTimerText("Sh 50m", out t) && t == new TimeSpan(5, 50, 0), "'Sh 50m' is 5h 50m (" + t + ")");
        Check(Readers.TryTimerText("5h 50m", out t) && t == new TimeSpan(5, 50, 0), "'5h 50m' stays 5h 50m");
        Check(Readers.TryTimerText("50m", out t) && t == TimeSpan.FromMinutes(50), "'50m' stays 50 minutes");
        Check(Readers.TryTimerText("ld 15h", out t) && t == new TimeSpan(1, 15, 0, 0), "'ld 15h' is 1d 15h (" + t + ")");
        Check(Readers.TryTimerText("g3h 55m", out t) && t == new TimeSpan(3, 55, 0), "'g3h 55m' (junk glued to the first number) is 3h 55m (" + t + ")");
        Check(Readers.TryTimerText("22h 11m", out t) && t == new TimeSpan(22, 11, 0), "'22h 11m' stays 22h 11m");
        Check(!Readers.TryTimerText("", out t) && !Readers.TryTimerText("Forge", out t), "Empty or wordy text is not a timer");

        IOcr ocr = GameOcr();
        if (ocr == null) { Console.WriteLine("  (Windows OCR unavailable: the live frame part is skipped)"); return; }
        Frame home = Frame.FromPng(Path.Combine(project, "research", "live-w5", "w5-home-forge-timer-5h50m.png"));
        HomeForgeInfo info = Readers.HomeForge(home, ocr);
        Check(info.Level == 19, "w5 Home: Forge Level 19 (" + info.Level + ")");
        Check(info.Timer.HasValue && info.Timer.Value == new TimeSpan(5, 50, 0), "w5 Home: the timer under the button reads 5h 50m (" + (info.Timer.HasValue ? info.Timer.Value.ToString() : "none") + ", text '" + info.TimerText + "'; " + string.Join("; ", info.Notes) + ")");
    }
}
