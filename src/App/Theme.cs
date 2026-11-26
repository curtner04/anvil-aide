using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace AnvilAide.App
{
    /// <summary>
    /// Light and dark colour sets. MainWindow.xaml defines every brush key once (dark defaults) and all styles use
    /// DynamicResource, so swapping the entries here restyles the whole window, including pages built in code.
    /// </summary>
    public static class Theme
    {
        static readonly Dictionary<string, string> Dark = new Dictionary<string, string>
        {
            { "Bg", "#14100E" }, { "Card", "#1F1915" }, { "Card2", "#2A221D" }, { "Input", "#17120F" }, { "Border", "#3A2E27" },
            { "Text", "#F1E9E2" }, { "Muted", "#B4A69A" }, { "Accent", "#F2A33A" }, { "AccentFg", "#1A1209" }, { "AccentText", "#F2A33A" },
            { "BtnBg", "#3A2E27" }, { "Good", "#7CCB6B" }, { "GoodBg", "#223019" }, { "Warn", "#F2A33A" }, { "WarnBg", "#3A2A12" },
            { "Bad", "#FF8A7A" }, { "BadBg", "#4A1F1B" }, { "BannerBg", "#8C231C" }, { "Selected", "#33291F" }
        };

        static readonly Dictionary<string, string> Light = new Dictionary<string, string>
        {
            { "Bg", "#F4F0EB" }, { "Card", "#FFFFFF" }, { "Card2", "#F6F1EC" }, { "Input", "#FFFFFF" }, { "Border", "#DDD2C7" },
            { "Text", "#2A211C" }, { "Muted", "#6B5F55" }, { "Accent", "#B8691C" }, { "AccentFg", "#FFFFFF" }, { "AccentText", "#9A5412" },
            { "BtnBg", "#EBE3DB" }, { "Good", "#2E7D32" }, { "GoodBg", "#E3F1E0" }, { "Warn", "#9A5600" }, { "WarnBg", "#FFF0D2" },
            { "Bad", "#B3261E" }, { "BadBg", "#FBE3E0" }, { "BannerBg", "#B3261E" }, { "Selected", "#F1E7DC" }
        };

        public static bool IsDark { get; private set; } = true;

        /// <summary>True when Windows' "app mode" is dark (HKCU ...\Themes\Personalize\AppsUseLightTheme = 0). Light when unknown.</summary>
        public static bool SystemIsDark()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    object value = key == null ? null : key.GetValue("AppsUseLightTheme");
                    if (value is int) return (int)value == 0;
                }
            }
            catch (Exception) { }
            return false;
        }

        /// <summary>Applies "auto", "light" or "dark" to the resource dictionary.</summary>
        public static void Apply(ResourceDictionary resources, string mode)
        {
            bool dark = mode == "dark" || (mode != "light" && SystemIsDark());
            IsDark = dark;
            foreach (var kv in dark ? Dark : Light)
                resources[kv.Key] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(kv.Value));
        }
    }
}
