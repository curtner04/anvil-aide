using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using AnvilAide.Core;

namespace AnvilAide.App
{
    /// <summary>
    /// The top of the Best pets and Best mount cards (0.6.11): one short status line (<see cref="ScanCard.StatusLine"/>), short warnings only while they
    /// matter, and the locked cards behind a "Show locked" toggle instead of one run-on paragraph.
    /// </summary>
    public sealed class ScanHeader
    {
        readonly TextBlock info;
        readonly StackPanel warnings, lockedHost;
        readonly Button toggle;
        readonly string noun;
        bool open;
        int lockedCount;
        string lockedSig;

        public ScanHeader(TextBlock info, StackPanel warnings, Button toggle, StackPanel lockedHost, string noun)
        {
            this.info = info; this.warnings = warnings; this.toggle = toggle; this.lockedHost = lockedHost; this.noun = noun;
            toggle.Click += (s, e) => { open = !open; Sync(); };
            Sync();
        }

        /// <summary>Shows <paramref name="inv"/>; <paramref name="empty"/> is the line when nothing was scanned, <paramref name="extra"/> more warnings (the stat card).</summary>
        public void Show(PetInventory inv, bool alreadyBest, string empty, IEnumerable<string> extra, DateTime nowUtc)
        {
            info.Text = inv == null ? empty : ScanCard.StatusLine(inv, noun, nowUtc);
            var lines = ScanCard.Warnings(inv, noun, alreadyBest, nowUtc);
            if (extra != null) lines.AddRange(extra.Where(x => !string.IsNullOrWhiteSpace(x)));
            warnings.Children.Clear();
            foreach (string w in lines)
            {
                var t = Ui.Text("⚠  " + w, "Warn", false, 12.5, true);
                t.Margin = new Thickness(0, 0, 0, 3);
                warnings.Children.Add(t);
            }
            warnings.Visibility = lines.Count == 0 ? Visibility.Collapsed : Visibility.Visible;

            List<string> locked = ScanCard.LockedLines(inv);
            var failed = inv == null || inv.LockFailed == null ? new List<string>() : inv.LockFailed;
            string sig = string.Join("\n", locked) + "|" + string.Join("\n", failed);
            if (sig != lockedSig)
            {
                lockedSig = sig;
                lockedHost.Children.Clear();
                foreach (string l in locked)
                {
                    var t = Ui.Text(l, "Muted", false, 12, true);
                    t.Margin = new Thickness(0, 0, 0, 2);
                    lockedHost.Children.Add(t);
                }
                foreach (string f in failed)
                {
                    var t = Ui.Text("Not locked: " + f, "Warn", false, 12, true);
                    t.Margin = new Thickness(0, 0, 0, 2);
                    lockedHost.Children.Add(t);
                }
            }
            lockedCount = locked.Count + failed.Count;
            Sync();
        }

        void Sync()
        {
            toggle.Visibility = lockedCount == 0 ? Visibility.Collapsed : Visibility.Visible;
            toggle.Content = open ? "Hide locked " + noun + "s" : "Show locked " + noun + "s";
            lockedHost.Visibility = open && lockedCount > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
    }
}
