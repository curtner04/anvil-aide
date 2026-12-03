using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using AnvilAide.Combat;
using AnvilAide.Core;
using AnvilAide.Remote;
using AnvilAide.Tasks;

namespace AnvilAide.App
{
    /// <summary>
    /// Mounts (0.5.0, the owner 2026-11-25: "a 'mount finder' ... that will find the best mount for my current build"): the best single mount for the owner's stat goals
    /// and real strength, Scan mounts now, Equip this mount, and every mount the last scan read. The recommendation is recomputed here, off the UI thread,
    /// whenever the scan, the card or the goals change, exactly as on the Pets page.
    /// </summary>
    public sealed class MountsPage : PageBase
    {
        const string Xaml = """
<ScrollViewer xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" VerticalScrollBarVisibility="Auto" Padding="0,0,8,0">
 <StackPanel>
  <Border Style="{DynamicResource CardBorder}">
   <StackPanel>
    <Grid>
     <Grid.ColumnDefinitions><ColumnDefinition Width="*"/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions>
     <StackPanel>
      <TextBlock Text="BEST MOUNT" Style="{DynamicResource Cap}"/>
      <TextBlock x:Name="ScanInfo" Style="{DynamicResource MutedText}" TextWrapping="Wrap" Margin="0,0,0,4"/>
      <StackPanel x:Name="ScanWarnings" Visibility="Collapsed" Margin="0,0,0,2"/>
      <Button x:Name="ShowLocked" Style="{DynamicResource Small}" HorizontalAlignment="Left" Margin="0,2,0,6" Visibility="Collapsed" ToolTip="The mounts locked in the game, and any that Auto lock could not lock"/>
      <StackPanel x:Name="LockedHost" Visibility="Collapsed" Margin="0,0,0,8"/>
     </StackPanel>
     <StackPanel Grid.Column="1" Orientation="Horizontal" VerticalAlignment="Top">
      <Button x:Name="ScanMounts" Content="Scan mounts now" Style="{DynamicResource Ghost}" MinWidth="120" Margin="0,0,8,0" ToolTip="Open every mount's info popup (free) and read it; nothing is changed"/>
      <Button x:Name="EquipMount" Content="Equip this mount" Style="{DynamicResource Primary}" MinWidth="120" ToolTip="Remove the mount you ride and equip the recommended one in the game (never Summon, never Upgrade)"/>
     </StackPanel>
    </Grid>
    <Border x:Name="ScanOffNote" Style="{DynamicResource NoteBorder}" Visibility="Collapsed" Margin="0,0,0,8">
     <TextBlock TextWrapping="Wrap" Foreground="{DynamicResource Warn}" Text="Scanning your mounts is switched off (the Mounts card on the Dashboard), so this list is not read or refreshed."/>
    </Border>
    <TextBlock x:Name="Summary" Style="{DynamicResource H2}" TextWrapping="Wrap" Margin="0,4,0,6"/>
    <StackPanel x:Name="BestHost"/>
    <StackPanel x:Name="Reasons" Margin="0,8,0,0"/>
    <StackPanel x:Name="Warnings" Margin="0,4,0,0"/>
    <TextBlock x:Name="Alternatives" Style="{DynamicResource MutedText}" TextWrapping="Wrap" FontSize="12" Margin="0,8,0,0"/>
    <Grid Margin="0,10,0,0">
     <Grid.ColumnDefinitions><ColumnDefinition Width="*"/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions>
     <TextBlock x:Name="GoalsLine" Style="{DynamicResource MutedText}" TextWrapping="Wrap" FontSize="12" VerticalAlignment="Center"/>
     <Button x:Name="EditGoals" Grid.Column="1" Content="Edit goals" Style="{DynamicResource Ghost}" MinWidth="100" ToolTip="Open Settings at Stat goals (the same goals the Pets page uses)"/>
    </Grid>
   </StackPanel>
  </Border>
  <Border Style="{DynamicResource CardBorder}">
   <StackPanel>
    <TextBlock Text="YOUR MOUNTS" Style="{DynamicResource Cap}"/>
    <StackPanel x:Name="MountsHost"/>
   </StackPanel>
  </Border>
 </StackPanel>
</ScrollViewer>
""";

        readonly Table mounts;
        string planSig, tableSig;
        int planSerial;
        PetPlan shown;
        readonly ScanHeader header;
        PetInventory headInv;
        bool headNoCard;

        public MountsPage(UiContext ctx) : base(ctx)
        {
            Root = Ui.Load(Xaml);
            mounts = new Table(new TableCol("Mount"), new TableCol("Damage", 76, true), new TableCol("Health", 76, true), new TableCol("Substats", 260), new TableCol("", 92));
            Get<StackPanel>("MountsHost").Children.Add(mounts.Panel);
            Get<Button>("ScanMounts").Click += (s, e) => Ctx.Run(RemoteCommands.RunNow, UiContext.Args("task", TaskIds.Mounts));
            Get<Button>("EquipMount").Click += (s, e) => Equip();
            header = new ScanHeader(Txt("ScanInfo"), Get<StackPanel>("ScanWarnings"), Get<Button>("ShowLocked"), Get<StackPanel>("LockedHost"), "mount");
            Get<Button>("EditGoals").Click += (s, e) => { if (!Ctx.OpenSettingsSection(SettingsPage.GoalsCaption)) Ctx.SetStatus("Settings could not be opened.", true); };
        }

        public override string Title { get { return "Mounts"; } }
        public override string[] RequiredNames { get { return new[] { "ScanInfo", "ScanWarnings", "ShowLocked", "LockedHost", "ScanMounts", "EquipMount", "ScanOffNote", "Summary", "BestHost", "Reasons", "Warnings", "GoalsLine", "EditGoals", "MountsHost" }; } }

        static string GoalSig(GoalOptions g)
        {
            return string.Join(";", g.Goals.Select(x => x.Stat + "=" + x.Target.ToString(CultureInfo.InvariantCulture))) + "|" + g.Step.ToString(CultureInfo.InvariantCulture)
                + "|" + g.StrengthWeight.ToString(CultureInfo.InvariantCulture) + "|" + g.Weapon;
        }

        public override void Reload()
        {
            if (!Ctx.HasHost) return;
            AutomationSettings a = Ctx.Host.GetSettings().Automation;
            GoalOptions saved = a.Goals ?? new GoalOptions();
            saved.Normalize();
            bool scanOn = a.Mounts != null && a.Mounts.Enabled;
            Get<Border>("ScanOffNote").Visibility = scanOn ? Visibility.Collapsed : Visibility.Visible;
            Txt("GoalsLine").Text = saved.Goals.Count == 0
                ? "No stat goals yet: the pick follows real strength alone."
                : "Goals, most important first: " + string.Join(", ", saved.Goals.Select(g => g.Stat + " " + g.Target.ToString("0.##", CultureInfo.InvariantCulture) + "%")) + ".";
            Knowledge k = Ctx.Host.Knowledge;
            PetInventory inv = k.Mounts;
            StatCard card = k.OwnCard;

            headInv = inv;
            headNoCard = card == null;
            ShowHeader();

            RemoteTask task = Ctx.Status == null ? null : Ctx.Status.Tasks.FirstOrDefault(t => t.Id == TaskIds.Mounts);
            bool running = task != null && task.Running;
            Get<Button>("ScanMounts").IsEnabled = !running && scanOn;
            Get<Button>("ScanMounts").Content = running ? "Working..." : "Scan mounts now";
            Get<Button>("ScanMounts").ToolTip = scanOn ? "Open every mount's info popup (free) and read it; nothing is changed" : "Switch on the Mounts task on the Dashboard first";

            string sig = (inv == null ? "-" : inv.ScannedUtc.Ticks + "/" + (inv.EquippedUtc.HasValue ? inv.EquippedUtc.Value.Ticks : 0) + "/" + inv.Pets.Count(p => p.Equipped))
                + "|" + (card == null ? "-" : card.CapturedUtc.Ticks.ToString()) + "|" + GoalSig(saved);
            if (sig != planSig)
            {
                planSig = sig;
                if (inv == null) Show(null);
                else
                {
                    int serial = ++planSerial;
                    GoalOptions g = saved;
                    DateTime now = Ctx.NowUtc;
                    Txt("Summary").Text = shown == null ? "Working out the best mount..." : Txt("Summary").Text;
                    Task.Run(() => PetPlanner.PlanMount(card, inv, g, now)).ContinueWith(t =>
                    {
                        if (serial != planSerial) return;
                        Ctx.Dispatcher.BeginInvoke(new Action(() => { if (serial == planSerial) Show(t.Status == System.Threading.Tasks.TaskStatus.RanToCompletion ? t.Result : null); }));
                    });
                }
            }
            Get<Button>("EquipMount").IsEnabled = !running && scanOn && shown != null && shown.Best != null && !shown.AlreadyBest;
            ShowTable(inv);
        }

        void Show(PetPlan plan)
        {
            shown = plan;
            ShowHeader();
            var best = Get<StackPanel>("BestHost");
            best.Children.Clear();
            Txt("Summary").Text = plan == null ? "No recommendation yet." : plan.Summary ?? "";
            Bullets("Reasons", plan == null ? null : plan.Reasons, "Muted");
            Bullets("Warnings", plan == null ? null : plan.Warnings, "Warn");
            Txt("Alternatives").Text = plan == null || plan.Alternatives.Count == 0 ? ""
                : "Next best: " + string.Join("   |   ", plan.Alternatives.Select(o => string.Join(", ", o.Pets.Select(Short)) + " (" + o.Score.ToString("0.#", CultureInfo.InvariantCulture) + " pts)"));
            if (plan != null && plan.Best != null)
                foreach (string m in plan.Best.Pets)
                {
                    var line = Ui.Text(m, null, true, 13, true);
                    line.Margin = new Thickness(0, 0, 0, 3);
                    best.Children.Add(line);
                }
            RemoteTask task = Ctx.Status == null ? null : Ctx.Status.Tasks.FirstOrDefault(t => t.Id == TaskIds.Mounts);
            AutomationSettings a = Ctx.HasHost ? Ctx.Host.GetSettings().Automation : null;
            bool scanOn = a != null && a.Mounts != null && a.Mounts.Enabled;
            Get<Button>("EquipMount").IsEnabled = (task == null || !task.Running) && scanOn && plan != null && plan.Best != null && !plan.AlreadyBest;
        }

        /// <summary>The short status, the warnings that still matter and the locked list (0.6.11: was one run-on line with every lock and old swap problem).</summary>
        void ShowHeader()
        {
            header.Show(headInv, shown != null && shown.AlreadyBest, "No mount scan yet. Press Scan mounts now, or let the Mounts task run in its next round.",
                headNoCard ? new[] { "Your stat card has not been read yet (My stats), so only the goals can be compared." } : null, Ctx.NowUtc);
        }

        static string Short(string describe)
        {
            int colon = describe == null ? -1 : describe.IndexOf(':');
            return colon > 0 ? describe.Substring(0, colon) : describe;
        }

        void Bullets(string host, IEnumerable<string> lines, string key)
        {
            var panel = Get<StackPanel>(host);
            panel.Children.Clear();
            if (lines == null) return;
            foreach (string line in lines.Where(l => !string.IsNullOrWhiteSpace(l)).Distinct())
            {
                var t = Ui.Text("•  " + line, key, false, 12.5, true);
                t.Margin = new Thickness(0, 0, 0, 3);
                panel.Children.Add(t);
            }
        }

        void ShowTable(PetInventory inv)
        {
            string sig = inv == null ? "-" : inv.ScannedUtc.Ticks + "/" + string.Join(",", inv.Pets.Select(p => p.Signature() + p.Equipped + p.Locked));
            if (sig == tableSig) return;
            tableSig = sig;
            mounts.Clear();
            if (inv != null)
                foreach (PetCard m in inv.Pets.OrderByDescending(p => p.Equipped).ThenByDescending(p => p.Damage + p.Health / 4))
                {
                    string stats = string.Join(", ", m.Stats.Select(kv => (kv.Value < 0 ? "-" : "+") + Math.Abs(kv.Value).ToString("0.##", CultureInfo.InvariantCulture) + "% " + kv.Key));
                    FrameworkElement worn = m.Equipped ? Ui.Pill("EQUIPPED", "AccentFg", "Accent", 10) : (FrameworkElement)Ui.Text("", "Muted");
                    mounts.Add(m.Equipped ? "Selected" : null, Cell.Of(m.Label() + (m.Level.HasValue ? "  Lv. " + m.Level.Value : "") + (m.Locked == true ? "  (locked)" : ""), null, m.Equipped), Cell.Of(PetCard.Short(m.Damage), "Muted"),
                        Cell.Of(PetCard.Short(m.Health), "Muted"), Cell.Of(stats, null, false, stats), worn);
                }
            mounts.SetEmpty("No mounts read yet.");
        }

        void Equip()
        {
            if (!Ctx.HasHost) return;
            CommandResult r = Ctx.Host.EquipMount();
            Ctx.SetStatus(r == null ? "No answer from the engine." : r.Message, r == null || !r.Ok);
        }
    }
}
