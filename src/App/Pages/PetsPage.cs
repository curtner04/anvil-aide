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
using AnvilAide.Vision;

namespace AnvilAide.App
{
    /// <summary>
    /// Pets (0.4.0): the best three pets for the owner's ordered stat goals and his real strength, the saved goals (edited in Settings &gt; Stat goals since 0.4.1),
    /// Scan pets now, Equip these pets, and every pet the last scan read. The recommendation is recomputed here, off the UI thread, whenever the scan, the card or the goals change.
    /// </summary>
    public sealed class PetsPage : PageBase
    {
        const string Xaml = """
<ScrollViewer xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" VerticalScrollBarVisibility="Auto" Padding="0,0,8,0">
 <StackPanel>
  <Border Style="{DynamicResource CardBorder}">
   <StackPanel>
    <Grid>
     <Grid.ColumnDefinitions><ColumnDefinition Width="*"/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions>
     <StackPanel>
      <TextBlock Text="BEST PETS" Style="{DynamicResource Cap}"/>
      <TextBlock x:Name="ScanInfo" Style="{DynamicResource MutedText}" TextWrapping="Wrap" Margin="0,0,0,4"/>
      <StackPanel x:Name="ScanWarnings" Visibility="Collapsed" Margin="0,0,0,2"/>
      <Button x:Name="ShowLocked" Style="{DynamicResource Small}" HorizontalAlignment="Left" Margin="0,2,0,6" Visibility="Collapsed" ToolTip="The pets locked in the game, and any that Auto lock could not lock"/>
      <StackPanel x:Name="LockedHost" Visibility="Collapsed" Margin="0,0,0,8"/>
     </StackPanel>
     <StackPanel Grid.Column="1" Orientation="Horizontal" VerticalAlignment="Top">
      <Button x:Name="ScanPets" Content="Scan pets now" Style="{DynamicResource Ghost}" MinWidth="110" Margin="0,0,8,0" ToolTip="Open every pet's info popup (free) and read it; nothing is changed"/>
      <Button x:Name="EquipPets" Content="Equip these pets" Style="{DynamicResource Primary}" MinWidth="120" ToolTip="Remove and equip pets in the game so you wear the recommended three (never Upgrade, never Slot +1)"/>
     </StackPanel>
    </Grid>
    <Border x:Name="ScanOffNote" Style="{DynamicResource NoteBorder}" Visibility="Collapsed" Margin="0,0,0,8">
     <TextBlock TextWrapping="Wrap" Foreground="{DynamicResource Warn}" Text="Scanning your pets is switched off (the Eggs card on the Dashboard), so this list is not read or refreshed. Hatching eggs is a separate switch and keeps working."/>
    </Border>
    <TextBlock x:Name="Summary" Style="{DynamicResource H2}" TextWrapping="Wrap" Margin="0,4,0,6"/>
    <StackPanel x:Name="BestHost"/>
    <StackPanel x:Name="Reasons" Margin="0,8,0,0"/>
    <StackPanel x:Name="Warnings" Margin="0,4,0,0"/>
    <TextBlock x:Name="Alternatives" Style="{DynamicResource MutedText}" TextWrapping="Wrap" FontSize="12" Margin="0,8,0,0"/>
   </StackPanel>
  </Border>
  <Border Style="{DynamicResource CardBorder}">
   <StackPanel>
    <Grid>
     <Grid.ColumnDefinitions><ColumnDefinition Width="*"/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions>
     <StackPanel>
      <TextBlock Text="STAT GOALS" Style="{DynamicResource Cap}"/>
      <TextBlock Style="{DynamicResource MutedText}" TextWrapping="Wrap" Margin="0,0,0,6" Text="The pick above follows these goals, most important first, and your real strength. They are edited in Settings, Stat goals."/>
     </StackPanel>
     <Button x:Name="EditGoals" Grid.Column="1" Content="Edit goals" Style="{DynamicResource Ghost}" MinWidth="100" VerticalAlignment="Top" ToolTip="Open Settings at Stat goals"/>
    </Grid>
    <StackPanel x:Name="GoalRows"/>
    <TextBlock x:Name="GoalWeights" Style="{DynamicResource MutedText}" TextWrapping="Wrap" FontSize="12" Margin="0,6,0,0"/>
   </StackPanel>
  </Border>
  <Border Style="{DynamicResource CardBorder}">
   <StackPanel>
    <TextBlock Text="YOUR PETS" Style="{DynamicResource Cap}"/>
    <StackPanel x:Name="PetsHost"/>
   </StackPanel>
  </Border>
 </StackPanel>
</ScrollViewer>
""";

        readonly Table pets;
        string planSig, tableSig, goalSig;
        int planSerial;
        PetPlan shown;
        readonly ScanHeader header;
        PetInventory headInv;
        bool headNoCard;

        public PetsPage(UiContext ctx) : base(ctx)
        {
            Root = Ui.Load(Xaml);
            pets = new Table(new TableCol("Pet"), new TableCol("Damage", 76, true), new TableCol("Health", 76, true), new TableCol("Substats", 260), new TableCol("", 92));
            Get<StackPanel>("PetsHost").Children.Add(pets.Panel);
            Get<Button>("ScanPets").Click += (s, e) => Ctx.Run(RemoteCommands.RunNow, UiContext.Args("task", TaskIds.Pets));
            Get<Button>("EquipPets").Click += (s, e) => Equip();
            header = new ScanHeader(Txt("ScanInfo"), Get<StackPanel>("ScanWarnings"), Get<Button>("ShowLocked"), Get<StackPanel>("LockedHost"), "pet");
            Get<Button>("EditGoals").Click += (s, e) => { if (!Ctx.OpenSettingsSection(SettingsPage.GoalsCaption)) Ctx.SetStatus("Settings could not be opened.", true); };
        }

        public override string Title { get { return "Pets"; } }
        public override string[] RequiredNames { get { return new[] { "ScanInfo", "ScanWarnings", "ShowLocked", "LockedHost", "ScanPets", "EquipPets", "ScanOffNote", "Summary", "BestHost", "Reasons", "Warnings", "GoalRows", "EditGoals", "GoalWeights", "PetsHost" }; } }

        // ------------------------------------------------------------------ the saved goals (edited in Settings > Stat goals since 0.4.1)

        void ShowGoals(GoalOptions g)
        {
            string sig = string.Join(";", g.Goals.Select(x => x.Stat + "=" + x.Target.ToString(CultureInfo.InvariantCulture))) + "|" + g.Step.ToString(CultureInfo.InvariantCulture) + "|" + g.StrengthWeight.ToString(CultureInfo.InvariantCulture) + "|" + g.UseForGear + "|" + g.Weapon;
            if (sig == goalSig) return;
            goalSig = sig;
            var host = Get<StackPanel>("GoalRows");
            host.Children.Clear();
            if (g.Goals.Count == 0) host.Children.Add(Ui.Text("No goals yet: the pick follows real strength alone. Press Edit goals to add some.", "Muted", false, 12.5, true));
            for (int i = 0; i < g.Goals.Count; i++)
            {
                var line = Ui.Text((i + 1) + ".  " + g.Goals[i].Stat + "  " + g.Goals[i].Target.ToString("0.##", CultureInfo.InvariantCulture) + "%", null, i == 0, 13, true);
                line.Margin = new Thickness(0, 0, 0, 3);
                host.Children.Add(line);
            }
            string build = g.Weapon == GoalOptions.WeaponRanged ? "Ranged build. " : g.Weapon == GoalOptions.WeaponMelee ? "Melee build. " : "Build: follows your weapon. ";
            Txt("GoalWeights").Text = build + "Each goal counts " + g.Step.ToString("0.##", CultureInfo.InvariantCulture) + " of the one above; strength weight " + g.StrengthWeight.ToString("0.##", CultureInfo.InvariantCulture)
                + (g.UseForGear ? "; Auto forge gear uses them too." : "; Auto forge gear ignores them.");
        }

        // ------------------------------------------------------------------ recommendation


        public override void Reload()
        {
            if (!Ctx.HasHost) return;
            AutomationSettings a = Ctx.Host.GetSettings().Automation;
            GoalOptions saved = a.Goals ?? new GoalOptions();
            saved.Normalize();
            ShowGoals(saved);
            Get<Border>("ScanOffNote").Visibility = a.Pets != null && a.Pets.Enabled ? Visibility.Collapsed : Visibility.Visible;
            Knowledge k = Ctx.Host.Knowledge;
            PetInventory inv = k.Pets;
            StatCard card = k.OwnCard;

            headInv = inv;
            headNoCard = card == null;
            ShowHeader();

            RemoteTask task = Ctx.Status == null ? null : Ctx.Status.Tasks.FirstOrDefault(t => t.Id == TaskIds.Pets);
            bool running = task != null && task.Running;
            bool scanOn = a.Pets != null && a.Pets.Enabled;
            Get<Button>("ScanPets").IsEnabled = !running && scanOn;
            Get<Button>("ScanPets").Content = running ? "Working..." : "Scan pets now";
            Get<Button>("ScanPets").ToolTip = scanOn ? "Open every pet's info popup (free) and read it; nothing is changed" : "Switch on 'Scan my pets' on the Dashboard's Eggs card first";

            string goals = goalSig;
            string sig = (inv == null ? "-" : inv.ScannedUtc.Ticks + "/" + (inv.EquippedUtc.HasValue ? inv.EquippedUtc.Value.Ticks : 0) + "/" + inv.Pets.Count(p => p.Equipped)) + "|" + (card == null ? "-" : card.CapturedUtc.Ticks.ToString()) + "|" + goals;
            if (sig != planSig)
            {
                planSig = sig;
                if (inv == null) Show(null);
                else
                {
                    int serial = ++planSerial;
                    GoalOptions g = saved;
                    DateTime now = Ctx.NowUtc;
                    Txt("Summary").Text = shown == null ? "Working out the best three..." : Txt("Summary").Text;
                    Task.Run(() => PetPlanner.Plan(card, inv, g, now)).ContinueWith(t =>
                    {
                        if (serial != planSerial) return;
                        Ctx.Dispatcher.BeginInvoke(new Action(() => { if (serial == planSerial) Show(t.Status == System.Threading.Tasks.TaskStatus.RanToCompletion ? t.Result : null); }));
                    });
                }
            }
            Get<Button>("EquipPets").IsEnabled = !running && scanOn && shown != null && shown.Best != null && !shown.AlreadyBest;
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
            Txt("Alternatives").Text = plan == null || plan.Alternatives.Count == 0 ? "" : "Next best: " + string.Join("   |   ", plan.Alternatives.Select(o => string.Join(", ", o.Pets.Select(Short)) + " (" + o.Score.ToString("0.#", CultureInfo.InvariantCulture) + " pts)"));
            if (plan != null && plan.Best != null)
                foreach (string p in plan.Best.Pets)
                {
                    var line = Ui.Text(p, null, true, 13, true);
                    line.Margin = new Thickness(0, 0, 0, 3);
                    best.Children.Add(line);
                }
            RemoteTask task = Ctx.Status == null ? null : Ctx.Status.Tasks.FirstOrDefault(t => t.Id == TaskIds.Pets);
            bool scanOn = Ctx.HasHost && Ctx.Host.GetSettings().Automation.Pets.Enabled;
            Get<Button>("EquipPets").IsEnabled = (task == null || !task.Running) && scanOn && plan != null && plan.Best != null && !plan.AlreadyBest;
        }

        /// <summary>The short status, the warnings that still matter and the locked list (0.6.11: was one run-on line with every lock and old swap problem).</summary>
        void ShowHeader()
        {
            header.Show(headInv, shown != null && shown.AlreadyBest, "No pet scan yet. Press Scan pets now, or let the Pets task run in its next round.",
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
            pets.Clear();
            if (inv != null)
                foreach (PetCard p in inv.Pets.OrderByDescending(p => p.Equipped).ThenByDescending(p => p.Damage + p.Health / 4))
                {
                    string stats = string.Join(", ", p.Stats.Select(kv => "+" + kv.Value.ToString("0.#", CultureInfo.InvariantCulture) + "% " + kv.Key));
                    FrameworkElement worn = p.Equipped ? Ui.Pill("EQUIPPED", "AccentFg", "Accent", 10) : (FrameworkElement)Ui.Text("", "Muted");
                    pets.Add(p.Equipped ? "Selected" : null, Cell.Of(p.Label() + (p.Level.HasValue ? "  Lv. " + p.Level.Value : "") + (p.Locked == true ? "  (locked)" : ""), null, p.Equipped), Cell.Of(PetCard.Short(p.Damage), "Muted"),
                        Cell.Of(PetCard.Short(p.Health), "Muted"), Cell.Of(stats, null, false, stats), worn);
                }
            pets.SetEmpty("No pets read yet.");
        }

        void Equip()
        {
            if (!Ctx.HasHost) return;
            CommandResult r = Ctx.Host.EquipPets();
            Ctx.SetStatus(r == null ? "No answer from the engine." : r.Message, r == null || !r.Ok);
        }
    }
}
