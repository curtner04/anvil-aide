using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using AnvilAide.Remote;
using AnvilAide.Tasks;

namespace AnvilAide.App
{
    /// <summary>
    /// The clan war at a glance (what the read-only Clan war task last read from the game's War tab): who is playing whom and the score, the actions of
    /// each day with their points, Days &amp; Results and the rewards the war pays. The actions card steps through the days with ◀ ▶ or a button per day
    /// (0.3.12, the owner 2026-11-16: "so you can plan ahead"); it opens on today, whose button is filled and says "today". After the last day the page shows
    /// the Final Result: who won, the final war points, the tier points and when the next war begins.
    /// </summary>
    public sealed class WarPage : PageBase
    {
        const string Xaml = """
<ScrollViewer xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" VerticalScrollBarVisibility="Auto" Padding="0,0,8,0">
 <StackPanel>
  <Border x:Name="WarNote" Style="{DynamicResource NoteBorder}" Visibility="Collapsed" Margin="0,0,0,12"><TextBlock x:Name="WarNoteText" TextWrapping="Wrap" Foreground="{DynamicResource Warn}"/></Border>
  <Border Style="{DynamicResource CardBorder}">
   <Grid>
    <Grid.ColumnDefinitions><ColumnDefinition Width="*"/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions>
    <StackPanel>
     <TextBlock Text="CLAN WAR" Style="{DynamicResource Cap}"/>
     <TextBlock x:Name="WarTitle" Style="{DynamicResource H2}" TextWrapping="Wrap"/>
     <TextBlock x:Name="WarScore" FontSize="26" FontWeight="SemiBold" Margin="0,4,0,0"/>
     <TextBlock x:Name="WarLine" Margin="0,2,0,0" TextWrapping="Wrap"/>
     <TextBlock x:Name="WarSides" Style="{DynamicResource MutedText}" FontSize="12" Margin="0,4,0,0"/>
     <TextBlock x:Name="WarRead" Style="{DynamicResource MutedText}" FontSize="12" Margin="0,4,0,0"/>
    </StackPanel>
    <Button x:Name="RunWar" Grid.Column="1" Content="Run now" Style="{DynamicResource Primary}" VerticalAlignment="Top" MinWidth="96" ToolTip="Open the clan page's War tab and read it now (read only)"/>
   </Grid>
  </Border>
  <Border Style="{DynamicResource CardBorder}">
   <StackPanel>
    <TextBlock Text="ACTIONS BY DAY" Style="{DynamicResource Cap}"/>
    <Grid x:Name="DayNav" Margin="0,0,0,10">
     <Grid.ColumnDefinitions><ColumnDefinition Width="Auto"/><ColumnDefinition Width="*"/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions>
     <Button x:Name="DayPrev" Content="◀" Style="{DynamicResource Ghost}" Padding="12,5" VerticalAlignment="Center" ToolTip="The day before"/>
     <WrapPanel x:Name="DayChips" Grid.Column="1" HorizontalAlignment="Center" VerticalAlignment="Center" Margin="8,0"/>
     <Button x:Name="DayNext" Grid.Column="2" Content="▶" Style="{DynamicResource Ghost}" Padding="12,5" VerticalAlignment="Center" ToolTip="The next day"/>
    </Grid>
    <StackPanel Orientation="Horizontal">
     <TextBlock x:Name="DayTitle" Style="{DynamicResource H2}" VerticalAlignment="Center"/>
     <Border x:Name="DayBadge" CornerRadius="10" Padding="8,1,8,1" Margin="10,0,0,0" VerticalAlignment="Center" Visibility="Collapsed"><TextBlock x:Name="DayBadgeText" FontSize="11" FontWeight="SemiBold"/></Border>
    </StackPanel>
    <TextBlock x:Name="TodayInfo" Style="{DynamicResource MutedText}" FontSize="12" Margin="0,2,0,8"/>
    <StackPanel x:Name="TodayHost"/>
    <TextBlock x:Name="DayTotal" Style="{DynamicResource MutedText}" FontSize="12" Margin="0,8,0,0"/>
   </StackPanel>
  </Border>
  <Border Style="{DynamicResource CardBorder}">
   <StackPanel>
    <TextBlock Text="DAYS &amp; RESULTS" Style="{DynamicResource Cap}"/>
    <TextBlock x:Name="DaysInfo" Style="{DynamicResource MutedText}" FontSize="12" Margin="0,0,0,8"/>
    <StackPanel x:Name="DaysHost"/>
   </StackPanel>
  </Border>
  <Border Style="{DynamicResource CardBorder}">
   <StackPanel>
    <TextBlock Text="REWARDS" Style="{DynamicResource Cap}"/>
    <TextBlock x:Name="RewardsTitle" Style="{DynamicResource H2}" TextWrapping="Wrap"/>
    <TextBlock x:Name="RewardsLine" Style="{DynamicResource MutedText}" Margin="0,2,0,8"/>
    <WrapPanel x:Name="RewardsHost"/>
    <TextBlock x:Name="RewardsCollect" Margin="0,10,0,0" TextWrapping="Wrap"/>
   </StackPanel>
  </Border>
 </StackPanel>
</ScrollViewer>
""";

        readonly Table actions, days;
        ClanWarSnapshot snapshot;
        string signature;
        int shownToday = -1;
        /// <summary>The day picked with ◀ ▶ or a day button; 0 follows <see cref="DefaultDay"/> (today). Reset when the tab is opened and when a day ends.</summary>
        int picked;
        int shownDay, shownCount;

        public WarPage(UiContext ctx) : base(ctx)
        {
            Root = Ui.Load(Xaml);
            actions = new Table(new TableCol("Action"), new TableCol("Points", 90, true), new TableCol("", 190));
            days = new Table(new TableCol("Day", 56), new TableCol("Worth", 90, true), new TableCol("Winner", 110), new TableCol("Result"), new TableCol("MVP", 56));
            Get<StackPanel>("TodayHost").Children.Add(actions.Panel);
            Get<StackPanel>("DaysHost").Children.Add(days.Panel);
            Get<Button>("RunWar").Click += (s, e) => Ctx.Run(RemoteCommands.RunNow, UiContext.Args("task", TaskIds.ClanWar));
            Get<Button>("DayPrev").Click += (s, e) => Pick(shownDay - 1);
            Get<Button>("DayNext").Click += (s, e) => Pick(shownDay + 1);
        }

        /// <summary>Rows in the actions table (the day shown) and the Days &amp; Results table (for the self-test).</summary>
        public int TodayRowCount { get { return actions.Count; } }
        public int DaysRowCount { get { return days.Count; } }
        /// <summary>The day the actions card shows (for the self-test).</summary>
        public int ShownDay { get { return shownDay; } }

        public override string Title { get { return "War"; } }
        public override string[] RequiredNames
        {
            get
            {
                return new[] { "WarTitle", "WarScore", "WarLine", "WarSides", "WarRead", "RunWar", "DayNav", "DayPrev", "DayNext", "DayChips", "DayTitle", "DayBadge", "DayBadgeText",
                    "TodayInfo", "TodayHost", "DayTotal", "DaysInfo", "DaysHost", "RewardsTitle", "RewardsLine", "RewardsHost", "RewardsCollect", "WarNote", "WarNoteText" };
            }
        }

        /// <summary>Opening the tab shows today's actions again.</summary>
        public override void Shown()
        {
            picked = 0;
            signature = null;
            base.Shown();
        }

        public override void Reload()
        {
            if (!Ctx.HasHost) return;
            snapshot = Ctx.Host.Knowledge.ClanWar;
            Render();
        }

        /// <summary>The "Last read" line and the countdowns move with the clock, so they are refreshed every second without rebuilding the tables.</summary>
        public override void Tick()
        {
            if (snapshot == null) return;
            DateTime now = Ctx.NowUtc;
            // a day that ends while the tab is open moves "today" (and the card back to it) and brings up the old-reading note
            if (DayByClock(snapshot, now) != shownToday) { picked = 0; signature = null; Render(); return; }
            Txt("WarRead").Text = ReadLine(snapshot, now); Txt("WarLine").Text = StatusLine(snapshot, now); Txt("RewardsCollect").Text = CollectLine(snapshot, now);
            if (shownDay > 0) Txt("TodayInfo").Text = DayInfo(snapshot, shownDay, now);
            string note = StaleNote(snapshot, now);
            if (note != null && Get<Border>("WarNote").Visibility == Visibility.Visible) Txt("WarNoteText").Text = note;
        }

        void Pick(int day)
        {
            if (day < 1 || day > shownCount) return;
            picked = day;
            signature = null;
            Render();
        }

        // ------------------------------------------------------------------ text (pure, so the self-test can check it)

        /// <summary>The last day of the war (6 for the wars seen so far): the highest day in Days &amp; Results; 0 when the table was not read.</summary>
        public static int LastDay(ClanWarSnapshot s)
        {
            return s == null || s.Days == null || s.Days.Count == 0 ? 0 : s.Days.Max(d => d.Day);
        }

        /// <summary>
        /// The war day by the clock: the day that was read, plus one for every day end that has passed since (a war day lasts 24 hours and the
        /// page gave the time left of the day that was read). Equal to the day read while that reading is current. One past <see cref="LastDay"/>
        /// means the war should be over. Live 2026-11-15: the page could not be read on day 6, and the tab kept showing day 5 as "today".
        /// A Final Result reading (<see cref="ClanWarSnapshot.Ended"/>) stays on its last day.
        /// </summary>
        public static int DayByClock(ClanWarSnapshot s, DateTime nowUtc)
        {
            if (s == null || s.Day <= 0 || !s.InWar || s.Ended || !s.DayEndsUtc.HasValue || nowUtc < s.DayEndsUtc.Value) return s == null ? 0 : s.Day;
            int day = s.Day + 1 + (int)Math.Floor((nowUtc - s.DayEndsUtc.Value).TotalDays);
            int last = LastDay(s);
            return last > 0 ? Math.Min(day, last + 1) : day;
        }

        /// <summary>When the day <see cref="DayByClock"/> ends (null when the day's time left was never read).</summary>
        public static DateTime? DayEndsByClock(ClanWarSnapshot s, DateTime nowUtc)
        {
            if (s == null || !s.DayEndsUtc.HasValue) return null;
            return s.DayEndsUtc.Value.AddDays(Math.Max(0, DayByClock(s, nowUtc) - s.Day));
        }

        /// <summary>Today's war day, the one whose button stands out: the day by the clock while the war runs; 0 when no war is on or it is over (or should be by the clock).</summary>
        public static int Today(ClanWarSnapshot s, DateTime nowUtc)
        {
            if (s == null || !s.InWar || s.Ended) return 0;
            int day = DayByClock(s, nowUtc), last = LastDay(s);
            return last > 0 && day > last ? 0 : day;
        }

        /// <summary>How many day buttons the actions card has: the war's last day (and at least the day read and today).</summary>
        public static int DayCount(ClanWarSnapshot s, DateTime nowUtc)
        {
            if (s == null) return 0;
            return Math.Max(LastDay(s), Math.Max(s.Day, Today(s, nowUtc)));
        }

        /// <summary>The day the actions card opens on: today while the war runs; once it is over the last day; with no war on the last day that was read.</summary>
        public static int DefaultDay(ClanWarSnapshot s, DateTime nowUtc)
        {
            int today = Today(s, nowUtc), count = DayCount(s, nowUtc);
            if (today > 0) return today;
            if (count == 0) return 0;
            if (s.Ended || (s.InWar && DayByClock(s, nowUtc) > count)) return count;
            return Math.Min(Math.Max(s.Day, 1), count);
        }

        /// <summary>
        /// The objectives of a day: the page's own list for the day that was read, else the list Days &amp; Results gave for that day (the lists do not change
        /// during a war, so a coming day's list is known in advance). Empty when it was not read.
        /// </summary>
        public static List<ClanWarAction> ActionsFor(ClanWarSnapshot s, int day, out bool complete)
        {
            complete = false;
            if (s == null) return new List<ClanWarAction>();
            if (day == s.Day && s.TodayActions.Count > 0) { complete = s.TodayComplete; return s.TodayActions; }
            ClanWarDay d = s.Days.FirstOrDefault(x => x.Day == day);
            if (d == null) return new List<ClanWarAction>();
            complete = d.ActionsComplete;
            return d.Actions;
        }

        /// <summary>The tag beside the day's title (TODAY, TOMORROW, IN 3 DAYS, WON, LOST, OVER; empty for none) and its foreground and background keys.</summary>
        public static string DayBadge(ClanWarSnapshot s, int day, DateTime nowUtc, out string fg, out string bg)
        {
            fg = "Muted"; bg = "Card2";
            if (s == null || day <= 0) return "";
            int today = Today(s, nowUtc);
            if (today > 0 && day == today) { fg = "AccentFg"; bg = "Accent"; return "TODAY"; }
            if (today > 0 && day > today) return day == today + 1 ? "TOMORROW" : "IN " + (day - today) + " DAYS";
            ClanWarDay d = s.Days.FirstOrDefault(x => x.Day == day);
            if (d != null && d.Winner.Length > 0)
            {
                if (d.WonByUs) { fg = "Good"; bg = "GoodBg"; return "WON"; }
                fg = "Bad"; bg = "BadBg"; return "LOST";
            }
            return Over(s, day, today, nowUtc) ? "OVER" : "";
        }

        static bool Over(ClanWarSnapshot s, int day, int today, DateTime nowUtc)
        {
            return (today > 0 && day < today) || s.Ended || (s.InWar && DayByClock(s, nowUtc) > day) || (!s.InWar && day < s.Day);
        }

        /// <summary>The line under the day's title: how the day stands by the clock (today and its time left, when it starts, or over and who won it), its worth and its list.</summary>
        public static string DayInfo(ClanWarSnapshot s, int day, DateTime nowUtc)
        {
            if (s == null || day <= 0) return "";
            int today = Today(s, nowUtc);
            ClanWarDay d = s.Days.FirstOrDefault(x => x.Day == day);
            bool complete;
            List<ClanWarAction> list = ActionsFor(s, day, out complete);
            var parts = new List<string>();
            if (today > 0 && day == today)
            {
                string left = TimeLeftText(s, nowUtc);
                parts.Add("Today" + (left.Length > 0 ? ", " + left : "") + ".");
                if (day > s.Day && list.Count > 0) parts.Add("Its list was read before the day began (the lists do not change during a war).");
            }
            else if (today > 0 && day > today)
            {
                DateTime? end = DayEndsByClock(s, nowUtc);
                if (end.HasValue) parts.Add("Starts in " + Fmt.Duration(end.Value.AddDays(day - today - 1) - nowUtc) + ".");
            }
            else if (d != null && d.Winner.Length > 0)
                parts.Add("Won by [" + d.Winner.Trim('[', ']') + "]" + (d.HasResult ? ": " + Num(d.ResultOurPoints) + " vs " + Num(d.ResultTheirPoints) + " points" : "") + ".");
            else if (Over(s, day, today, nowUtc))
                parts.Add(!s.Ended && s.InWar && day >= s.Day ? "Over; its result has not been read yet." : "Over.");
            if (d != null && d.WinningPoints >= 0) parts.Add("Worth " + d.WinningPoints + " war point" + (d.WinningPoints == 1 ? "" : "s") + " to the clan that wins it.");
            parts.Add(list.Count == 0 ? "Its objectives have not been read yet."
                : list.Count + " action" + (list.Count == 1 ? "" : "s") + (complete ? "" : " (the end of the list was not reached, so some may be missing)") + "; the points go to your clan's war score.");
            return string.Join(" ", parts);
        }

        /// <summary>War points so far, as the game's War Results counts them ("9 : 0"): the Worth of every day each clan has won.</summary>
        public static long WarPoints(ClanWarSnapshot s, bool ours)
        {
            if (s == null || s.Days == null) return 0;
            return s.Days.Where(d => d.WinningPoints > 0 && d.Winner.Length > 0 && d.WonByUs == ours).Sum(d => d.WinningPoints);
        }

        /// <summary>"15h 11m left" for the current day (by the clock when the reading is old); "day over" once the time has passed; empty when the time was not read or the war is over.</summary>
        public static string TimeLeftText(ClanWarSnapshot s, DateTime nowUtc)
        {
            if (s != null && s.Ended) return "";
            DateTime? end = DayEndsByClock(s, nowUtc);
            if (!end.HasValue) return "";
            int last = LastDay(s);
            if (last > 0 && DayByClock(s, nowUtc) > last) return "";
            TimeSpan left = end.Value - nowUtc;
            return left <= TimeSpan.Zero ? "day over" : Fmt.Duration(left) + " left";
        }

        public static string StatusLine(ClanWarSnapshot s, DateTime nowUtc)
        {
            if (s == null) return "";
            if (s.Ended) return EndedLine(s, nowUtc);
            var parts = new List<string>();
            int today = DayByClock(s, nowUtc), last = LastDay(s);
            if (last > 0 && today > last) parts.Add("the war should be over by now");
            else if (today > s.Day) parts.Add("Day " + today + (last > 0 ? " of " + last : "") + " by the clock");
            else if (s.Day > 0) parts.Add("Day " + s.Day + (last > 0 ? " of " + last : ""));
            string left = TimeLeftText(s, nowUtc);
            if (left.Length > 0) parts.Add(left);
            if (s.Days.Count > 0) parts.Add("war points " + WarPoints(s, true) + " : " + WarPoints(s, false));
            if (!string.IsNullOrEmpty(s.Mvp) && today == s.Day) parts.Add("MVP " + s.Mvp);
            return string.Join("  ·  ", parts);
        }

        /// <summary>The status line after the last day (the Final Result): "The war is over · your clan won · +5 tier points · next war in 13h 00m · MVP Vessia".</summary>
        public static string EndedLine(ClanWarSnapshot s, DateTime nowUtc)
        {
            var parts = new List<string> { "The war is over" };
            if (s.WonByUs.HasValue) parts.Add(s.WonByUs.Value ? "your clan won" : "your clan lost");
            if (s.TierPoints.HasValue) parts.Add((s.TierPoints.Value > 0 ? "+" : "") + s.TierPoints.Value + " tier point" + (Math.Abs(s.TierPoints.Value) == 1 ? "" : "s"));
            if (s.NextWarUtc.HasValue) parts.Add(s.NextWarUtc.Value > nowUtc ? "next war in " + Fmt.Duration(s.NextWarUtc.Value - nowUtc) : "the next war has begun");
            if (!string.IsNullOrEmpty(s.Mvp)) parts.Add("MVP " + s.Mvp);
            return string.Join("  ·  ", parts);
        }

        public static string ReadLine(ClanWarSnapshot s, DateTime nowUtc)
        {
            if (s == null) return "";
            string text = "Last read " + Fmt.Ago(s.ReadUtc, nowUtc) + ".";
            if (s.LastTryUtc.HasValue && s.LastTryUtc.Value > s.ReadUtc && !string.IsNullOrEmpty(s.LastProblem)) text += " Last try " + Fmt.Ago(s.LastTryUtc.Value, nowUtc) + " failed.";
            return text;
        }

        /// <summary>
        /// Why what the tab shows is not today's war: the day that was read is over by the clock, the next war has begun since the Final Result was read,
        /// and/or the last try to read the page failed. Null while the reading is current and the last try worked.
        /// </summary>
        public static string StaleNote(ClanWarSnapshot s, DateTime nowUtc)
        {
            if (s == null || !s.InWar) return null;
            var parts = new List<string>();
            int today = DayByClock(s, nowUtc), last = LastDay(s);
            if (s.Ended)
            {
                if (s.NextWarUtc.HasValue && nowUtc >= s.NextWarUtc.Value)
                    parts.Add("The next war began " + Fmt.Ago(s.NextWarUtc.Value, nowUtc) + ". What is shown below is the war that ended, read " + Fmt.Ago(s.ReadUtc, nowUtc) + ".");
            }
            else if (today > s.Day)
            {
                string ended = s.DayEndsUtc.HasValue ? " ended " + Fmt.Ago(s.DayEndsUtc.Value, nowUtc) : " is over";
                parts.Add("Day " + s.Day + ended + (last > 0 && today > last ? ", and the war should be over by now." : "; by the clock it is day " + today + " now.")
                    + " What is shown below was read " + Fmt.Ago(s.ReadUtc, nowUtc) + ", on day " + s.Day + ".");
            }
            if (s.LastTryUtc.HasValue && s.LastTryUtc.Value > s.ReadUtc && !string.IsNullOrEmpty(s.LastProblem))
                parts.Add("The last try to read the war (" + Fmt.Ago(s.LastTryUtc.Value, nowUtc) + ") failed: " + s.LastProblem.TrimEnd('.') + ".");
            if (parts.Count == 0) return null;
            parts.Add("Press Run now to read it again.");
            return string.Join(" ", parts);
        }

        public static string ClanName(ClanWarClan c)
        {
            if (c == null) return "?";
            string name = string.IsNullOrEmpty(c.Name) ? "" : c.Name;
            string tag = string.IsNullOrEmpty(c.Tag) ? "" : "[" + c.Tag + "]";
            string both = (name + " " + tag).Trim();
            return both.Length == 0 ? "?" : both;
        }

        static string Side(ClanWarClan c)
        {
            var parts = new List<string>();
            if (!string.IsNullOrEmpty(c.Tier)) parts.Add(c.Tier);
            if (c.Server > 0) parts.Add("Server " + c.Server);
            return parts.Count == 0 ? "" : string.Join(", ", parts);
        }

        static string Num(double v) { return v.ToString("#,##0", CultureInfo.InvariantCulture); }

        public static string Points(ClanWarAction a)
        {
            return a.Variable ? "varies" : a.Points > 0 ? "+" + a.Points.ToString("#,##0", CultureInfo.InvariantCulture) : "?";
        }

        /// <summary>The big score: the score points during the war; the final war points ("13 : 0") once it is over.</summary>
        public static string ScoreText(ClanWarSnapshot s)
        {
            if (s == null) return "";
            if (s.Ended) return s.FinalOurs >= 0 && s.FinalTheirs >= 0 ? s.FinalOurs + "  :  " + s.FinalTheirs : "";
            return Num(s.Ours.Score) + "  :  " + Num(s.Theirs.Score);
        }

        public static string CollectLine(ClanWarSnapshot s, DateTime nowUtc)
        {
            if (s == null) return "";
            if (s.RewardsCollected && s.CollectedByUs && s.CollectedUtc.HasValue) return "Anvil Aide collected the rewards " + Fmt.Ago(s.CollectedUtc.Value, nowUtc) + ".";
            if (s.RewardsCollected) return "The rewards were collected.";
            if (s.CollectReady)
                return string.IsNullOrEmpty(s.CollectProblem) ? "The rewards are ready to collect. The next war read collects them (the Clan war card on the Dashboard)."
                    : "The rewards are ready to collect. Anvil Aide did not collect them: " + s.CollectProblem + ".";
            if (!s.CollectUtc.HasValue) return "";
            TimeSpan left = s.CollectUtc.Value - nowUtc;
            return left <= TimeSpan.Zero ? "Collect in: the war should be over now. The next war read collects the rewards unless that is off on the Dashboard's Clan war card." : "Collect in " + Fmt.Duration(left) + ".";
        }

        /// <summary>The line above the reward amounts: what they are (if the war ended now, or what the war paid).</summary>
        public static string RewardsLineText(ClanWarSnapshot s)
        {
            if (s == null) return "";
            switch (s.Outlook)
            {
                case "winning": return "If the war ended now your clan would win and each player would get:";
                case "losing": return "If the war ended now your clan would lose and each player would get:";
                case "won": return "Your clan won the war, and each player got:";
                case "lost": return "Your clan lost the war, and each player got:";
            }
            if (s.Rewards.Count == 0) return "";
            return s.Ended ? "The war paid each player:" : "If the war ended now each player would get:";
        }

        // ------------------------------------------------------------------ rendering

        void Render()
        {
            ClanWarSnapshot s = snapshot;
            DateTime now = Ctx.NowUtc;
            bool on = true;
            if (Ctx.Status != null && Ctx.Status.Tasks != null)
            {
                RemoteTask t = Ctx.Status.Tasks.FirstOrDefault(x => x.Id == TaskIds.ClanWar);
                on = t == null || t.Enabled;
            }
            string note = null;
            if (!on) note = "Clan war is off. Switch it on in the Dashboard's task list, then press Run now. Anvil Aide only reads the war pages: it never presses anything else there.";
            else if (s == null) note = "No war data yet. Press Run now to read the clan page's War tab (it opens the page, reads it and closes it again).";
            else if (!s.InWar) note = (string.IsNullOrEmpty(s.Note) ? "No war was showing." : s.Note) + (s.Day > 0 ? " What is shown below is from the last war that was read." : "");
            else note = StaleNote(s, now);
            Get<Border>("WarNote").Visibility = note == null ? Visibility.Collapsed : Visibility.Visible;
            Txt("WarNoteText").Text = note ?? "";

            shownToday = DayByClock(s, now);
            if (s == null || (s.Day == 0 && s.Days.Count == 0 && s.TodayActions.Count == 0))
            {
                Txt("WarTitle").Text = "No war read yet";
                Txt("WarScore").Text = "";
                Txt("WarLine").Text = "";
                Txt("WarSides").Text = "";
                Txt("WarRead").Text = s == null ? "" : ReadLine(s, now);
                Txt("TodayInfo").Text = ""; Txt("DayTitle").Text = ""; Txt("DayTotal").Text = ""; Txt("DaysInfo").Text = "";
                Get<Border>("DayBadge").Visibility = Visibility.Collapsed;
                Get<Grid>("DayNav").Visibility = Visibility.Collapsed;
                Txt("RewardsTitle").Text = ""; Txt("RewardsLine").Text = ""; Txt("RewardsCollect").Text = "";
                shownDay = 0; shownCount = 0;
                if (signature != "none")
                {
                    signature = "none";
                    actions.Clear(); actions.SetEmpty("Nothing to show yet.");
                    days.Clear(); days.SetEmpty("Nothing to show yet.");
                    Get<WrapPanel>("DayChips").Children.Clear();
                    Get<WrapPanel>("RewardsHost").Children.Clear();
                }
                return;
            }

            Txt("WarTitle").Text = ClanName(s.Ours) + "  vs  " + ClanName(s.Theirs);
            Txt("WarScore").Text = ScoreText(s);
            Txt("WarLine").Text = StatusLine(s, now);
            string ours = Side(s.Ours), theirs = Side(s.Theirs);
            Txt("WarSides").Text = ours.Length + theirs.Length == 0 ? "" : ours + "  vs  " + theirs;
            Txt("WarRead").Text = ReadLine(s, now);

            int todayByClock = shownToday, todayNow = Today(s, now), count = DayCount(s, now);
            int view = picked >= 1 && picked <= count ? picked : DefaultDay(s, now);
            string sig = s.ReadUtc.Ticks + ":" + s.Day + ":" + todayByClock + ":" + todayNow + ":" + count + ":" + view + ":" + (s.LastTryUtc.HasValue ? s.LastTryUtc.Value.Ticks : 0) + ":" + s.TodayActions.Count
                + ":" + s.Days.Count + ":" + s.Days.Sum(d => d.Actions.Count) + ":" + s.InWar + ":" + s.Ended + ":" + s.FinalOurs + ":" + s.RewardsCollected;
            if (sig == signature) { Txt("RewardsCollect").Text = CollectLine(s, now); return; }
            signature = sig;

            RenderDay(s, view, todayNow, count, now);

            // ---- days and results
            days.Clear();
            bool final = s.Ended && s.FinalOurs >= 0 && s.FinalTheirs >= 0;
            Txt("DaysInfo").Text = s.Days.Count == 0 ? "" : (s.Ended ? "Final war points: " : "War points so far: ") + (final ? s.FinalOurs : WarPoints(s, true)) + " for your clan, "
                + (final ? s.FinalTheirs : WarPoints(s, false)) + " for theirs (days won " + s.OurDaysWon + " : " + s.TheirDaysWon + "). \"Worth\" is the war points a won day adds."
                + (todayByClock > s.Day ? " Days that ended after the last read show no winner yet." : "");
            foreach (ClanWarDay d in s.Days)
            {
                bool isToday = d.Day == todayNow;
                // a day that ended after the last read has no winner yet in this reading; an earlier day without one stays blank, as the game showed it
                string winner = d.Winner.Length > 0 ? "[" + d.Winner.Trim('[', ']') + "]" : isToday ? "today" : d.Day < todayByClock && d.Day >= s.Day ? "over, not read yet" : "";
                string key = d.Winner.Length == 0 ? (isToday ? "Warn" : "Muted") : d.WonByUs ? "Good" : "Bad";
                string result = d.HasResult ? Num(d.ResultOurPoints) + " vs " + Num(d.ResultTheirPoints) : "";
                days.Add(isToday ? "Card2" : null, Cell.Of("Day " + d.Day, null, isToday),
                    Cell.Of(d.WinningPoints >= 0 ? d.WinningPoints.ToString(CultureInfo.InvariantCulture) : "?", "Muted"), Cell.Of(winner, key, d.Winner.Length > 0), Cell.Of(result), Cell.Of(d.HasMvp ? "yes" : "", "Muted"));
            }
            days.SetEmpty("Days & Results has not been read yet.");

            RenderRewards(s, now);
        }

        /// <summary>The actions card: a button per day (today's filled and labelled, the one shown outlined), ◀ ▶, the day's title and tag, and its list.</summary>
        void RenderDay(ClanWarSnapshot s, int view, int todayNow, int count, DateTime now)
        {
            shownDay = view; shownCount = count;
            WrapPanel chips = Get<WrapPanel>("DayChips");
            chips.Children.Clear();
            for (int n = 1; n <= count; n++)
            {
                int day = n;
                bool isToday = n == todayNow, selected = n == view;
                string fg, bg;
                string tag = DayBadge(s, n, now, out fg, out bg);
                Button chip = Ui.Button(isToday ? "Day " + n + " · today" : "Day " + n, () => Pick(day), isToday ? "Primary" : "Ghost",
                    "Show day " + n + "'s actions" + (tag.Length > 0 ? " (" + tag.ToLowerInvariant() + ")" : ""));
                chip.Margin = new Thickness(3, 2, 3, 2);
                chip.Padding = new Thickness(11, 4, 11, 4);
                chip.Tag = isToday ? "today" : null;
                if (selected)
                {
                    chip.FontWeight = FontWeights.Bold;
                    chip.BorderThickness = new Thickness(2);
                    Ui.Ref(chip, Control.BorderBrushProperty, isToday ? "Text" : "Accent");
                }
                else if (!isToday) Ui.Ref(chip, Control.ForegroundProperty, "Muted");
                chips.Children.Add(chip);
            }
            Get<Grid>("DayNav").Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
            Get<Button>("DayPrev").IsEnabled = view > 1;
            Get<Button>("DayNext").IsEnabled = view < count;

            Txt("DayTitle").Text = view > 0 ? "Day " + view + (count > 0 ? " of " + count : "") : "";
            string badgeFg, badgeBg;
            string badge = DayBadge(s, view, now, out badgeFg, out badgeBg);
            Border badgeBorder = Get<Border>("DayBadge");
            badgeBorder.Visibility = badge.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            Txt("DayBadgeText").Text = badge;
            Ui.Ref(badgeBorder, Border.BackgroundProperty, badgeBg);
            Ui.Ref(Txt("DayBadgeText"), TextBlock.ForegroundProperty, badgeFg);
            Txt("TodayInfo").Text = DayInfo(s, view, now);

            bool complete;
            List<ClanWarAction> list = ActionsFor(s, view, out complete);
            actions.Clear();
            foreach (ClanWarAction a in list)
                actions.Add(a.Gem ? "WarnBg" : null, Cell.Of(a.Name, a.Gem ? "Muted" : null), Cell.Of(Points(a), a.Gem ? "Muted" : null, !a.Gem), Cell.Of(a.Gem ? "Anvil Aide never does this" : "", "Warn"));
            actions.SetEmpty(view == todayNow ? "No actions were read for today." : "Day " + view + "'s objectives have not been read yet.");
            long total = list.Where(a => !a.Variable && !a.Gem).Sum(a => a.Points);
            Txt("DayTotal").Text = total > 0 ? "All the points together: " + Num(total) + " (clan fights and gem actions not counted)." : "";
        }

        void RenderRewards(ClanWarSnapshot s, DateTime now)
        {
            WrapPanel host = Get<WrapPanel>("RewardsHost");
            host.Children.Clear();
            Txt("RewardsTitle").Text = s.RewardsTotalPoints >= 0 ? "Total points earned: " + Num(s.RewardsTotalPoints) : "Rewards not read yet";
            Txt("RewardsLine").Text = RewardsLineText(s);
            foreach (ClanWarReward r in s.Rewards)
            {
                var pill = Ui.Pill(Num(r.Amount) + " " + r.Name, "Text", "Card2", 12);
                pill.Margin = new Thickness(0, 0, 8, 6);
                host.Children.Add(pill);
            }
            Txt("RewardsCollect").Text = CollectLine(s, now);
        }
    }
}
