using System;
using System.Globalization;

namespace AnvilAide.App
{
    /// <summary>Number, duration and time formatting shared by the pages (invariant digits, short English units).</summary>
    public static class Fmt
    {
        static readonly CultureInfo C = CultureInfo.InvariantCulture;

        /// <summary>Power and large amounts the way the game shows them: 339m, 4.1m, 12.5k, 1.2b.</summary>
        public static string Amount(double v)
        {
            if (double.IsNaN(v) || double.IsInfinity(v)) return "?";
            double a = Math.Abs(v);
            string sign = v < 0 ? "-" : "";
            if (a >= 1e12) return sign + Trim(a / 1e12) + "t";
            if (a >= 1e9) return sign + Trim(a / 1e9) + "b";
            if (a >= 1e6) return sign + Trim(a / 1e6) + "m";
            if (a >= 1e3) return sign + Trim(a / 1e3) + "k";
            return sign + Math.Round(a).ToString(C);
        }

        static string Trim(double x) { return x >= 100 ? Math.Round(x).ToString("0", C) : x >= 10 ? x.ToString("0.#", C) : x.ToString("0.##", C); }

        public static string Percent(double fraction) { return Math.Round(fraction * 100).ToString("0", C) + "%"; }

        /// <summary>"+4.6%" / "-1.8%" from a value already in percent.</summary>
        public static string Signed(double percent, int decimals = 1)
        {
            if (double.IsNaN(percent) || double.IsInfinity(percent)) return "?";
            if (Math.Round(percent, decimals) == 0) return "0%";
            string s = Math.Abs(percent).ToString("0." + new string('0', decimals), C);
            return (percent > 0 ? "+" : "-") + s + "%";
        }

        public static string Number(double v, int decimals = 1)
        {
            if (double.IsNaN(v) || double.IsInfinity(v)) return "?";
            return v.ToString(decimals <= 0 ? "0" : "0." + new string('#', decimals), C);
        }

        public static string Duration(TimeSpan t)
        {
            if (t < TimeSpan.Zero) t = TimeSpan.Zero;
            if (t.TotalSeconds < 60) return ((int)t.TotalSeconds) + "s";
            if (t.TotalMinutes < 60) return ((int)t.TotalMinutes) + "m " + t.Seconds.ToString("00", C) + "s";
            if (t.TotalHours < 48) return ((int)t.TotalHours) + "h " + t.Minutes.ToString("00", C) + "m";
            return ((int)t.TotalDays) + "d " + t.Hours + "h";
        }

        /// <summary>"in 1h 12m" or "due now".</summary>
        public static string Until(DateTime utc, DateTime nowUtc)
        {
            TimeSpan t = utc - nowUtc;
            return t.TotalSeconds <= 0 ? "due now" : "in " + Duration(t);
        }

        public static string Ago(DateTime utc, DateTime nowUtc)
        {
            TimeSpan t = nowUtc - utc;
            if (t.TotalSeconds < 10) return "just now";
            if (t.TotalSeconds < 60) return ((int)t.TotalSeconds) + "s ago";
            if (t.TotalMinutes < 60) return ((int)t.TotalMinutes) + "m ago";
            if (t.TotalHours < 48) return ((int)t.TotalHours) + "h " + t.Minutes + "m ago";
            return ((int)t.TotalDays) + "d ago";
        }

        public static string Clock(DateTime utc) { return utc.ToLocalTime().ToString("HH:mm", C); }
        public static string Stamp(DateTime utc) { return utc.ToLocalTime().ToString("yyyy-MM-dd HH:mm", C); }
    }
}
