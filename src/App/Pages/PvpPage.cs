using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using AnvilAide.Combat;
using AnvilAide.Core;
using AnvilAide.Remote;
using AnvilAide.Tasks;

namespace AnvilAide.App
{
    /// <summary>My stats, the last PvP scan (P(win) with its uncertainty band, expected stars, the recommendation) and Scan now.</summary>
    public sealed class PvpPage : PageBase
    {
        const string Xaml = """
<ScrollViewer xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" VerticalScrollBarVisibility="Auto" Padding="0,0,8,0">
 <StackPanel>
  <Border Style="{DynamicResource CardBorder}">
   <StackPanel>
    <TextBlock Text="MY STATS" Style="{DynamicResource Cap}"/>
    <TextBlock x:Name="OwnName" Style="{DynamicResource H2}"/>
    <TextBlock x:Name="OwnLine" Margin="0,2,0,0" TextWrapping="Wrap"/>
    <TextBlock x:Name="OwnLoadout" Style="{DynamicResource MutedText}" Margin="0,2,0,0"/>
    <WrapPanel x:Name="OwnStats" Margin="0,10,0,0"/>
    <TextBlock x:Name="OwnAge" Style="{DynamicResource MutedText}" FontSize="12" Margin="0,4,0,0"/>
   </StackPanel>
  </Border>
  <Border Style="{DynamicResource CardBorder}">
   <StackPanel>
    <Grid>
     <Grid.ColumnDefinitions><ColumnDefinition Width="*"/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions>
     <StackPanel>
      <TextBlock Text="LAST SCAN" Style="{DynamicResource Cap}"/>
      <TextBlock x:Name="ScanInfo" Style="{DynamicResource MutedText}" Margin="0,0,0,8"/>
     </StackPanel>
     <Button x:Name="ScanNow" Grid.Column="1" Content="Scan now" Style="{DynamicResource Primary}" VerticalAlignment="Top" MinWidth="96" ToolTip="Open the offered opponents' profiles (free) and recompute the odds. Stops early at a +5 opponent you beat at least 90% of the time"/>
    </Grid>
    <StackPanel x:Name="ScanHost"/>
    <TextBlock x:Name="Recommendation" FontWeight="SemiBold" Margin="0,10,0,0" TextWrapping="Wrap"/>
   </StackPanel>
  </Border>
  <Border Style="{DynamicResource CardBorder}">
   <StackPanel>
    <TextBlock Text="HOW TO READ THIS" Style="{DynamicResource Cap}"/>
    <StackPanel x:Name="Notes"/>
   </StackPanel>
  </Border>
 </StackPanel>
</ScrollViewer>
""";

        Table table;
        string signature;

        public PvpPage(UiContext ctx) : base(ctx)
        {
            Root = Ui.Load(Xaml);
            table = new Table(new TableCol("Opponent"), new TableCol("Power", 80, true), new TableCol("Stars", 56, true), new TableCol("P(win)  and band", 170), new TableCol("Exp. stars", 80, true), new TableCol("", 118));
            Get<StackPanel>("ScanHost").Children.Add(table.Panel);
            Get<Button>("ScanNow").Click += (s, e) => Ctx.Run(RemoteCommands.ScanPvp);
        }

        public override string Title { get { return "PvP"; } }
        public override string[] RequiredNames { get { return new[] { "OwnName", "OwnLine", "OwnStats", "ScanNow", "ScanHost", "Recommendation", "Notes" }; } }

        sealed class Row { public string Name; public double Power; public int Stars; public double P, Low, High, Expected; public bool Recommended; }

        public override void Reload()
        {
            if (!Ctx.HasHost) return;
            Knowledge k = Ctx.Host.Knowledge;
            ShowOwn(k.OwnCard);

            PvpScan scan = k.Pvp;
            List<Row> rows;
            DateTime? scanned = null;
            string note = null;
            int tickets = -1, rank = -1;
            if (scan != null)
            {
                rows = scan.Candidates.Select(c => new Row
                {
                    Name = c.Card == null || string.IsNullOrEmpty(c.Card.Name) ? "Opponent " + (c.Row + 1) : c.Card.Name, Power = c.Card == null ? 0 : c.Card.Power, Stars = c.Stars,
                    P = c.WinProbability, Low = c.WinLow, High = c.WinHigh, Expected = c.ExpectedStars, Recommended = c.Recommended
                }).ToList();
                scanned = scan.ScannedUtc; note = scan.Note; tickets = scan.Tickets; rank = scan.Rank;
            }
            else
            {
                PvpReport report = Ctx.Host.GetPvp();
                rows = report == null || !report.HasScan ? new List<Row>() : report.Opponents.Select(o => new Row
                {
                    Name = o.Name, Power = o.Power, Stars = o.Stars, P = o.WinProbability, Low = o.WinLow ?? o.WinProbability, High = o.WinHigh ?? o.WinProbability,
                    Expected = o.ExpectedStars, Recommended = o.Recommended
                }).ToList();
                if (report != null && report.ScannedMs.HasValue) scanned = Ctx.ToUtc(report.ScannedMs.Value);
                if (report != null) note = report.Note;
            }

            string sig = (scanned.HasValue ? scanned.Value.Ticks.ToString() : "-") + ":" + rows.Count + ":" + string.Join(",", rows.Select(r => r.Name + r.P));
            if (sig != signature)
            {
                signature = sig;
                table.Clear();
                foreach (Row r in rows.OrderByDescending(r => r.Expected))
                {
                    string key = r.P >= 0.7 ? "Good" : r.P >= 0.45 ? "Warn" : "Bad";
                    string band = Fmt.Percent(r.P) + "   (" + Fmt.Percent(r.Low) + " to " + Fmt.Percent(r.High) + ")";
                    string tip = r.High - r.Low > 0.10 ? "A wide band: the result depends on assumptions the game does not show (skills, windup)." : "A narrow band: the assumptions barely matter here.";
                    FrameworkElement pick = r.Recommended ? Ui.Pill("RECOMMENDED", "AccentFg", "Accent", 10) : (FrameworkElement)Ui.Text("", "Muted");
                    table.Add(r.Recommended ? "Selected" : null, Cell.Of(r.Name, null, r.Recommended), Cell.Of(Fmt.Amount(r.Power), "Muted"), Cell.Of(new string('★', Math.Max(0, Math.Min(3, r.Stars))), "Warn"),
                        Cell.Of(band, key, true, tip), Cell.Of(Fmt.Number(r.Expected, 2), null, r.Recommended), pick);
                }
                table.SetEmpty("No PvP scan yet. Press Scan now, or let the PvP task run in its next round.");
            }
            var best = rows.FirstOrDefault(r => r.Recommended);
            Txt("Recommendation").Text = best == null ? "" : "Best pick: " + best.Name + " (" + Fmt.Percent(best.P) + " to win, " + Fmt.Number(best.Expected, 2) + " expected stars).";

            var parts = new List<string>();
            if (scanned.HasValue) parts.Add("Scanned " + Fmt.Ago(scanned.Value, Ctx.NowUtc));
            if (tickets >= 0) parts.Add(tickets + " ticket" + (tickets == 1 ? "" : "s") + " left");
            if (rank > 0) parts.Add("rank " + rank);
            Txt("ScanInfo").Text = parts.Count == 0 ? "Nothing scanned yet." : string.Join("  ·  ", parts);

            var scanBtn = Get<Button>("ScanNow");
            RemoteTask pvpTask = Ctx.Status == null ? null : Ctx.Status.Tasks.FirstOrDefault(t => t.Id == TaskIds.Pvp);
            scanBtn.IsEnabled = pvpTask == null || !pvpTask.Running;
            scanBtn.Content = pvpTask != null && pvpTask.Running ? "Scanning..." : "Scan now";

            ShowNotes(note);
        }

        void ShowOwn(StatCard own)
        {
            var chips = Get<WrapPanel>("OwnStats");
            if (own == null)
            {
                Txt("OwnName").Text = "Not read yet";
                Txt("OwnLine").Text = "The My stats task opens your profile (the i on the home screen) and reads it.";
                Txt("OwnLoadout").Text = "";
                Txt("OwnAge").Text = "";
                chips.Children.Clear();
                return;
            }
            Txt("OwnName").Text = string.IsNullOrEmpty(own.Name) ? "You" : own.Name;
            Txt("OwnLine").Text = "Power " + Fmt.Amount(own.Power) + "   ·   Forge level " + own.ForgeLevel + "   ·   Total damage " + Fmt.Amount(own.TotalDamage) + "   ·   Total health " + Fmt.Amount(own.TotalHealth);
            var load = new List<string> { own.Skills + " skill" + (own.Skills == 1 ? "" : "s"), own.Pets + " pet" + (own.Pets == 1 ? "" : "s"), own.Mount ? "mount" : "no mount" };
            if (own.Weapon != WeaponKind.Unknown) load.Add(own.Weapon.ToString().ToLowerInvariant() + " weapon");
            if (own.Fairy != null && !string.IsNullOrEmpty(own.Fairy.Name)) load.Add("fairy " + own.Fairy.Name + (own.Fairy.Level > 0 ? " Lv. " + own.Fairy.Level : ""));
            Txt("OwnLoadout").Text = string.Join("  ·  ", load);
            Txt("OwnAge").Text = (own.CapturedUtc == default(DateTime) ? "" : "Read " + Fmt.Ago(own.CapturedUtc, Ctx.NowUtc)) + (own.Complete ? "" : "  ·  some values could not be read with confidence");
            string sig = string.Join(",", own.Stats.Select(kv => kv.Key + kv.Value));
            if ((string)chips.Tag == sig) return;
            chips.Tag = sig;
            chips.Children.Clear();
            foreach (var kv in own.Stats)
            {
                var chip = Ui.Pill(kv.Key + "  " + Fmt.Number(kv.Value, 1) + "%", "Text", "Card2", 12);
                chip.Margin = new Thickness(0, 0, 8, 6);
                chip.Padding = new Thickness(10, 3, 10, 3);
                chips.Children.Add(chip);
            }
        }

        void ShowNotes(string scanNote)
        {
            var notes = Get<StackPanel>("Notes");
            string sig = scanNote ?? "";
            if ((string)notes.Tag == sig) return;
            notes.Tag = sig;
            notes.Children.Clear();
            var lines = new List<string>();
            if (!string.IsNullOrEmpty(scanNote)) lines.Add(scanNote);
            lines.AddRange(Odds.StandingNotes);
            lines.Add("The band shows how much the answer moves if the unknowns (attack windup, the PvP health bonus) are different. A wide band means treat the number as a rough guide.");
            foreach (string line in lines.Distinct())
            {
                var row = new Grid { Margin = new Thickness(0, 0, 0, 4) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                var dot = Ui.Text("•", "Muted");
                dot.VerticalAlignment = VerticalAlignment.Top;
                var text = Ui.Text(line, "Muted", false, 12.5, true);
                text.VerticalAlignment = VerticalAlignment.Top;
                Grid.SetColumn(text, 1);
                row.Children.Add(dot); row.Children.Add(text);
                notes.Children.Add(row);
            }
        }
    }
}
