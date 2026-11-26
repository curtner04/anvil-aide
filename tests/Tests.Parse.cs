using System;
using AnvilAide.Vision;

public static partial class Tests
{
    static void Amount(string text, double expected)
    {
        double v;
        bool ok = Parse.TryAmount(text, out v);
        Check(ok && v == expected, "TryAmount('" + text + "') = " + expected + (ok ? (v == expected ? "" : " (got " + v + ")") : " (rejected)"));
    }

    static void NoAmount(string text)
    {
        double v;
        Check(!Parse.TryAmount(text, out v), "TryAmount rejects '" + text + "'");
    }

    static void Duration(string text, TimeSpan expected)
    {
        TimeSpan t;
        bool ok = Parse.TryDuration(text, out t);
        Check(ok && t == expected, "TryDuration('" + text + "') = " + expected + (ok ? (t == expected ? "" : " (got " + t + ")") : " (rejected)"));
    }

    static void NoDuration(string text)
    {
        TimeSpan t;
        Check(!Parse.TryDuration(text, out t), "TryDuration rejects '" + text + "'");
    }

    static void Stat(string text, string expectedStat, double expectedPct)
    {
        string stat; double pct;
        bool ok = Parse.TryStatLine(text, out stat, out pct);
        Check(ok && stat == expectedStat && Math.Abs(pct - expectedPct) < 1e-9,
            "TryStatLine('" + text + "') = " + expectedPct + "% " + expectedStat + (ok ? (stat == expectedStat && Math.Abs(pct - expectedPct) < 1e-9 ? "" : " (got " + pct + "% " + stat + ")") : " (rejected)"));
    }

    static void NoStat(string text)
    {
        string stat; double pct;
        Check(!Parse.TryStatLine(text, out stat, out pct), "TryStatLine rejects '" + text + "'");
    }

    static void Fraction(string text, int a, int b)
    {
        int x, y;
        bool ok = Parse.TryFraction(text, out x, out y);
        Check(ok && x == a && y == b, "TryFraction('" + text + "') = " + a + "/" + b + (ok ? "" : " (rejected)"));
    }

    static void NoFraction(string text)
    {
        int x, y;
        Check(!Parse.TryFraction(text, out x, out y), "TryFraction rejects '" + text + "'");
    }

    static TimeSpan D(int days, int hours, int minutes, int seconds)
    {
        return new TimeSpan(days, hours, minutes, seconds);
    }

    [TestGroup("Parse")]

    static void ParseTests()
    {
        // Amounts (decimal arithmetic inside, so 14.2m is exactly 14,200,000)
        Amount("14.2m", 14200000); Amount("396k", 396000); Amount("1.57b", 1570000000); Amount("20696", 20696);
        Amount("1.12/s", 1.12); Amount("1.09/m", 1.09); Amount("3.05m", 3050000); Amount("7m", 7000000);
        Amount("164M", 164000000); Amount("1,234", 1234); Amount("+5k", 5000); Amount("0", 0); Amount(" 83.5m ", 83500000);
        Amount("2.5t", 2.5e12); Amount("1q", 1e15);
        Amount("l4.2m", 14200000);     // OCR read the 1 as a lower-case L
        Amount("2O696", 20696);         // OCR read a 0 as the letter O
        NoAmount(""); NoAmount("abc"); NoAmount("1.2.3m"); NoAmount("m"); NoAmount("14.2x"); NoAmount("1e5"); NoAmount("12 345"); NoAmount("Total Damage");
        double perSecond;
        Check(Parse.TryRatePerSecond("1.12/s", out perSecond) && perSecond == 1.12, "TryRatePerSecond reads 1.12/s");
        Check(Parse.TryRatePerSecond("1.09/m", out perSecond) && Math.Abs(perSecond - 1.09 / 60) < 1e-12, "TryRatePerSecond converts per-minute to per-second");
        Check(!Parse.TryRatePerSecond("14.2m", out perSecond), "TryRatePerSecond rejects a plain amount");

        // Durations
        Duration("1d 17h", D(1, 17, 0, 0)); Duration("17h 55m", D(0, 17, 55, 0)); Duration("39m 9s", D(0, 0, 39, 9)); Duration("42s", D(0, 0, 0, 42));
        Duration("1d17h", D(1, 17, 0, 0)); Duration("2h 21m", D(0, 2, 21, 0)); Duration("18m 38s", D(0, 0, 18, 38)); Duration("15h 59m", D(0, 15, 59, 0));
        Duration("3d 19h", D(3, 19, 0, 0)); Duration("53d 13h", D(53, 13, 0, 0)); Duration("1h", D(0, 1, 0, 0)); Duration("0s", TimeSpan.Zero);
        Duration("1d 2h 3m 4s", D(1, 2, 3, 4));
        // Timers embedded in text, as the game shows them
        Duration("50.9% (1d 17h)", D(1, 17, 0, 0));
        Duration("50.9% (ld 17h)", D(1, 17, 0, 0));        // OCR output observed on 30-tech-root.png at 3x
        Duration("50.9% (ld 1,7h)", D(1, 17, 0, 0));       // OCR output observed at 2x: a stray comma inside "17"
        Duration("Collection time: 21m 18s", D(0, 0, 21, 18));
        Duration("Season ends in: 3d 19h", D(3, 19, 0, 0));
        // OCR repairs
        Duration("lh 14m", D(0, 1, 14, 0)); Duration("Ih 14m", D(0, 1, 14, 0)); Duration("|h 14m", D(0, 1, 14, 0)); Duration("l5h 59m", D(0, 15, 59, 0));
        Duration("ld 17h", D(1, 17, 0, 0)); Duration("1Oh 5m", D(0, 10, 5, 0)); Duration("17b 55m", D(0, 17, 55, 0));
        Duration("1:02:03", D(0, 1, 2, 3)); Duration("5:07", D(0, 0, 5, 7));
        // Partial or impossible reads are rejected, never turned into a smaller number
        NoDuration("Bh 30m"); NoDuration(""); NoDuration("abc"); NoDuration("30"); NoDuration("h 30m"); NoDuration("17h 55");
        NoDuration("5h 75m"); NoDuration("1d 30h"); NoDuration("2m 90s"); NoDuration("50.9% (Complete)"); NoDuration("50.9%"); NoDuration("28.4%");
        NoDuration("m 9s"); NoDuration("39m 9"); NoDuration("1:75"); NoDuration("Ready!"); NoDuration("Empty");

        // Review additions: boundary values, decimals that are not timers, and hostile input that must not throw.
        Duration("1d", D(1, 0, 0, 0)); Duration("12h 0m", D(0, 12, 0, 0)); Duration("0m", TimeSpan.Zero);
        NoDuration("1.5m");                 // a decimal amount is not a timer (it used to become 15 minutes)
        NoDuration("1.7h"); NoDuration("999"); NoDuration("1,234"); NoDuration("-5s"); NoDuration("1d 1d"); NoDuration("1h30");
        NoDuration("99999999999999999999d"); NoDuration("99999999999:00:00"); NoDuration("1d 99999999999999999999h"); NoDuration("4000d");
        Duration("1" + (char)0xA0 + "d 2h", D(1, 2, 0, 0));   // a non-breaking space between the parts
        Amount("1.5m", 1500000); Amount("999", 999); NoAmount("-5"); NoAmount("99999999999999999999999999999999999999999q"); NoAmount("1d");
        NoStat("+99999999999999999999999999999% Health"); NoStat("+40% Skill Damage Cooldown"); NoStat("-+5% Health");
        Stat("+40% Critical Chance", "Critical Chance", 40); Stat("-6.49% Skill Cooldown", "Skill Cooldown", -6.49); Stat((char)0x2212 + "6.49% Skill Cooldown", "Skill Cooldown", -6.49);
        NoFraction("1234567/5"); NoFraction("-1/5"); NoFraction("99999999999999999999/5");

        // Hostile input: no parser may throw, whatever the OCR produced.
        var rng = new Random(2026);
        string alphabet = "0123456789dhmsDHMS:.,; %()[]-+/\\kKbBqQtTlIoO| xyz\t" + (char)0xA0 + (char)0x2212 + (char)0xC5;
        int thrown = 0; string firstBad = null;
        for (int i = 0; i < 30000; i++)
        {
            var chars = new char[rng.Next(0, 40)];
            for (int c = 0; c < chars.Length; c++) chars[c] = alphabet[rng.Next(alphabet.Length)];
            string s = new string(chars);
            try
            {
                double d; TimeSpan t; string name; double pct; int a, b;
                Parse.TryAmount(s, out d); Parse.TryRatePerSecond(s, out d); Parse.TryDuration(s, out t); Parse.TryStatLine(s, out name, out pct); Parse.TryFraction(s, out a, out b); Parse.MatchStat(s);
            }
            catch (Exception ex) { thrown++; if (firstBad == null) firstBad = "'" + s + "' -> " + ex.GetType().Name; }
        }
        Check(thrown == 0, "30,000 random strings never make a parser throw" + (firstBad == null ? "" : " (first: " + firstBad + ")"));

        // Stat lines
        Stat("+278% Critical Damage", "Critical Damage", 278); Stat("-6.49% Skill Cooldown", "Skill Cooldown", -6.49);
        Stat("+40% Critical Chance", "Critical Chance", 40); Stat("+54.6% Double Chance", "Double Chance", 54.6); Stat("+47.5% Damage", "Damage", 47.5);
        Stat("+28.5% Ranged Damage", "Ranged Damage", 28.5); Stat("+137% Attack Speed", "Attack Speed", 137); Stat("+57.3% Health", "Health", 57.3);
        Stat("+12.6% Health Regen", "Health Regen", 12.6); Stat("+76.3% Lifesteal", "Lifesteal", 76.3); Stat("+5% Block Chance", "Block Chance", 5);
        Stat("+49.1% Melee Damage", "Melee Damage", 49.1); Stat("+30% Skill Damage", "Skill Damage", 30); Stat("+1,234% Damage", "Damage", 1234);
        Stat("+278% critical Damage", "Critical Damage", 278);   // observed OCR output (lower-case c)
        Stat("+54.6% Double chance", "Double Chance", 54.6);     // observed OCR output
        Stat("+76.3% Life Steal", "Lifesteal", 76.3); Stat("+278% Cnitical Damage", "Critical Damage", 278); Stat("+2O% Damage", "Damage", 20);
        Stat("278% Critical Damage", "Critical Damage", 278);     // missing sign reads as positive
        NoStat("Critical Damage"); NoStat("+278% Unknown Stat"); NoStat("278 Critical Damage"); NoStat(""); NoStat("+% Damage"); NoStat("+278%"); NoStat("Lv. 19 Forge");
        Equal("Damage", Parse.MatchStat("Damage"), "MatchStat keeps Damage distinct from Melee/Ranged/Skill Damage");
        Equal("Health", Parse.MatchStat("Health"), "MatchStat keeps Health distinct from Health Regen");
        Check(Parse.MatchStat("Dodge Chance") == null, "MatchStat rejects a label that is not close to any known stat");

        // Fractions
        Fraction("4/5", 4, 5); Fraction("0/2", 0, 2); Fraction("10/10", 10, 10); Fraction(" 3 / 5 ", 3, 5); Fraction("0/1", 0, 1); Fraction("2l/30", 21, 30);
        NoFraction("5"); NoFraction("a/b"); NoFraction("4/0"); NoFraction("4/"); NoFraction("/5"); NoFraction(""); NoFraction("415"); NoFraction("4/5/6");
    }
}
