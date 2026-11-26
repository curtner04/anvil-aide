using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using AnvilAide.Core;
using AnvilAide.Device;
using AnvilAide.Engine;

namespace AnvilAide.App
{
    /// <summary>
    /// The first-run instance picker with a line-by-line connection check, stat goals, rounds, notifications, safety, the connection and the window
    /// preferences. Each task's own options are on its Dashboard card (0.5.1). Edits are held in the controls until Save (or Restart, which saves them).
    /// There is no gem option of any kind.
    /// </summary>
    public sealed class SettingsPage : PageBase
    {
        const string Xaml = """
<Grid xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
 <Grid.RowDefinitions><RowDefinition Height="*"/><RowDefinition Height="Auto"/></Grid.RowDefinitions>
 <ScrollViewer x:Name="SettingsScroll" VerticalScrollBarVisibility="Auto" Padding="0,0,8,0">
  <StackPanel>
   <Border x:Name="InstanceCard" Style="{DynamicResource CardBorder}" BorderThickness="1">
    <StackPanel>
     <TextBlock Text="BLUESTACKS INSTANCE" Style="{DynamicResource Cap}"/>
     <Border x:Name="FirstRunNote" Style="{DynamicResource NoteBorder}" Visibility="Collapsed" Margin="0,0,0,10">
      <TextBlock TextWrapping="Wrap" Foreground="{DynamicResource Warn}" FontWeight="SemiBold" Text="Welcome. Pick the BlueStacks instance that has Forge Master installed, check the connection, then press Save settings. Nothing is sent to the game until you press Start."/>
     </Border>
     <TextBlock Style="{DynamicResource MutedText}" Margin="0,0,0,8" Text="Anvil Aide only ever touches the instance chosen here. In that instance, BlueStacks Settings, Advanced, must have Android Debug Bridge (ADB) switched on."/>
     <Grid>
      <Grid.ColumnDefinitions><ColumnDefinition Width="*"/><ColumnDefinition Width="Auto"/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions>
      <ComboBox x:Name="InstancePicker" AutomationProperties.Name="BlueStacks instance"/>
      <Button x:Name="RefreshInstances" Grid.Column="1" Content="Refresh" Margin="8,0,0,0" ToolTip="Look for instances again"/>
      <Button x:Name="CheckConnection" Grid.Column="2" Content="Check connection" Style="{DynamicResource Primary}" Margin="8,0,0,0" ToolTip="Finds the instance and takes one screenshot. Sends no taps."/>
     </Grid>
     <TextBlock x:Name="InstanceHint" Style="{DynamicResource MutedText}" FontSize="12" Margin="0,6,0,0"/>
     <Grid x:Name="CheckArea" Margin="0,12,0,0" Visibility="Collapsed">
      <Grid.ColumnDefinitions><ColumnDefinition Width="*"/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions>
      <StackPanel>
       <TextBlock x:Name="CheckTitle" Style="{DynamicResource H2}" TextWrapping="Wrap"/>
       <StackPanel x:Name="ConnectionLines" Margin="0,8,0,0"/>
      </StackPanel>
      <Border Grid.Column="1" Margin="16,0,0,0" Width="110" Height="196" CornerRadius="6" ClipToBounds="True" Background="{DynamicResource Input}" VerticalAlignment="Top">
       <Grid><Image x:Name="CheckPreview" Stretch="Uniform" RenderOptions.BitmapScalingMode="HighQuality"/><TextBlock x:Name="CheckPreviewHint" Text="No screenshot" FontSize="11" Style="{DynamicResource MutedText}" HorizontalAlignment="Center" VerticalAlignment="Center"/></Grid>
      </Border>
     </Grid>
    </StackPanel>
   </Border>
   <Grid Margin="2,0,0,8">
    <Grid.ColumnDefinitions><ColumnDefinition Width="*"/><ColumnDefinition Width="Auto"/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions>
    <TextBlock Style="{DynamicResource MutedText}" FontSize="12" VerticalAlignment="Center" Text="Click a heading to open or close its section. Each task's own settings are on its card on the Dashboard."/>
    <Button x:Name="ExpandAllSections" Grid.Column="1" Content="Open all" Style="{DynamicResource Small}" Margin="0,0,8,0" ToolTip="Open every section"/>
    <Button x:Name="CollapseAllSections" Grid.Column="2" Content="Close all" Style="{DynamicResource Small}" ToolTip="Close every section"/>
   </Grid>
   <StackPanel x:Name="SettingsBody"/>
  </StackPanel>
 </ScrollViewer>
 <Border Grid.Row="1" Background="{DynamicResource Bg}" BorderBrush="{DynamicResource Border}" BorderThickness="0,1,0,0" Padding="0,10,8,0" Margin="0,4,0,0">
  <Grid>
   <Grid.ColumnDefinitions><ColumnDefinition Width="*"/><ColumnDefinition Width="Auto"/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions>
   <TextBlock x:Name="SettingsDirty" VerticalAlignment="Center" Foreground="{DynamicResource Warn}" FontSize="12"/>
   <Button x:Name="RevertSettings" Grid.Column="1" Content="Revert" Style="{DynamicResource Ghost}" Margin="0,0,8,0"/>
   <Button x:Name="SaveSettings" Grid.Column="2" Content="Save settings" Style="{DynamicResource Primary}" MinWidth="130"/>
  </Grid>
 </Border>
</Grid>
""";

        /// <summary>One settings card: a heading that opens and closes it (0.3.16; the owner, 2026-11-16: "Sections in settings should be collapsible with headings").</summary>
        sealed class SectionView
        {
            public string Caption;
            public Button Header;
            public StackPanel Body;
            public System.Windows.Shapes.Path Chevron;
            public TextBlock Changed;
            public TextBlock Count;
            public int Fields;
            public bool Open { get { return Body.Visibility == Visibility.Visible; } }
        }

        readonly List<SectionView> sections = new List<SectionView>();

        /// <summary>The section caption other pages link to (the Pets tab's "Edit goals" opens it). Each task's own settings are on its Dashboard card since 0.5.1.</summary>
        public const string GoalsCaption = "STAT GOALS";

        readonly SettingsForm form = new SettingsForm();
        List<SettingsForm.Field> fields { get { return form.Fields; } }
        bool loading;
        bool dirty;
        string loadedSignature;
        bool instanceTouched;
        bool built;
        StackPanel body;
        IList<InstanceChoice> instances = new List<InstanceChoice>();
        string suggestedInstance;
        DispatcherTimer revealTimer;

        public SettingsPage(UiContext ctx) : base(ctx)
        {
            Root = Ui.Load(Xaml);
            body = Get<StackPanel>("SettingsBody");
            form.Edited = f => { MarkDirty(); var v = f.Group as SectionView; if (v != null) v.Changed.Visibility = Visibility.Visible; };
            form.Added = f =>
            {
                var v = f.Group as SectionView;
                if (v == null) return;
                v.Fields++;
                v.Count.Text = v.Fields + (v.Fields == 1 ? " setting" : " settings");
            };
            BuildFields();
            RestoreSections();
            built = true;
            form.Ready = true;
            Get<Button>("SaveSettings").Click += (s, e) => { if (!dirty) Ctx.SetStatus("No changes to save."); else SavePending(); };
            Get<Button>("RevertSettings").Click += (s, e) => { dirty = false; loadedSignature = null; Reload(); Ctx.SetStatus("Settings reverted."); };
            Get<Button>("ExpandAllSections").Click += (s, e) => SetAllSections(true, true);
            Get<Button>("CollapseAllSections").Click += (s, e) => SetAllSections(false, true);
            Get<Button>("RefreshInstances").Click += (s, e) => LoadInstances(true);
            Get<Button>("CheckConnection").Click += (s, e) => CheckConnection();
            Get<ComboBox>("InstancePicker").SelectionChanged += (s, e) => { if (!loading) { instanceTouched = true; MarkDirty(); } };
        }

        public override string Title { get { return "Settings"; } }
        public override string[] RequiredNames { get { return new[] { "InstanceCard", "InstancePicker", "CheckConnection", "RefreshInstances", "ConnectionLines", "SettingsBody", "SaveSettings", "RevertSettings", "SettingsDirty", "FirstRunNote", "ExpandAllSections", "CollapseAllSections" }; } }
        public int FieldCount { get { return fields.Count; } }
        public int SectionCount { get { return sections.Count; } }
        public int OpenSectionCount { get { return sections.Count(x => x.Open); } }
        public override bool ReloadOnTimer { get { return !dirty; } }
        public override bool Dirty { get { return dirty; } }

        void Touch(SettingsForm.Field f) { form.Touch(f); }

        void MarkDirty()
        {
            if (loading || !built) return;
            dirty = true;
            Txt("SettingsDirty").Text = "Unsaved changes";
        }

        // ------------------------------------------------------------------ building the form

        /// <summary>The body of the section being built (the form's panel).</summary>
        StackPanel section { get { return form.Panel; } set { form.Panel = value; } }

        /// <summary>
        /// Starts a settings card. Its heading is a button that opens and closes the card; the controls added after this go into its body. Cards start
        /// closed, except the ones left open last time (<see cref="UiPrefs.OpenSettingsSections"/>). A card with unsaved edits says so on its heading.
        /// </summary>
        void Section(string caption, string intro = null)
        {
            var card = new Border();
            card.SetResourceReference(FrameworkElement.StyleProperty, "CardBorder");
            card.Padding = new Thickness(10, 8, 10, 8);
            card.Margin = new Thickness(0, 0, 0, 8);
            var outer = new StackPanel();

            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var chevron = new System.Windows.Shapes.Path
            {
                Data = System.Windows.Media.Geometry.Parse("M0,0 L5,4.5 L0,9"), StrokeThickness = 1.8, Width = 9, Height = 9, Stretch = System.Windows.Media.Stretch.None,
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(3, 0, 0, 0),
                RenderTransformOrigin = new Point(0.3, 0.5), StrokeStartLineCap = System.Windows.Media.PenLineCap.Round, StrokeEndLineCap = System.Windows.Media.PenLineCap.Round
            };
            chevron.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "Muted");
            var cap = new TextBlock { Text = caption, VerticalAlignment = VerticalAlignment.Center };
            cap.SetResourceReference(FrameworkElement.StyleProperty, "Cap");
            cap.Margin = new Thickness(0);
            cap.FontSize = 12;
            var changed = Ui.Text("Unsaved changes", "Warn", true, 11.5);
            changed.Margin = new Thickness(10, 0, 10, 0);
            changed.VerticalAlignment = VerticalAlignment.Center;
            changed.Visibility = Visibility.Collapsed;
            var count = Ui.Text("", "Muted", false, 11.5);
            count.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(cap, 1); Grid.SetColumn(changed, 2); Grid.SetColumn(count, 3);
            row.Children.Add(chevron); row.Children.Add(cap); row.Children.Add(changed); row.Children.Add(count);

            var header = new Button { Content = row, HorizontalAlignment = HorizontalAlignment.Stretch };
            header.SetResourceReference(FrameworkElement.StyleProperty, "SectionHeader");
            System.Windows.Automation.AutomationProperties.SetName(header, caption);
            System.Windows.Automation.AutomationProperties.SetHelpText(header, "Opens or closes this section");

            section = new StackPanel { Margin = new Thickness(6, 10, 6, 2), Visibility = Visibility.Collapsed };
            if (intro != null)
            {
                var t = Ui.Text(intro, "Muted", false, 12.5, true);
                t.Margin = new Thickness(0, -2, 0, 10);
                section.Children.Add(t);
            }
            outer.Children.Add(header);
            outer.Children.Add(section);
            card.Child = outer;
            body.Children.Add(card);

            var view = new SectionView { Caption = caption, Header = header, Body = section, Chevron = chevron, Changed = changed, Count = count };
            header.Click += (s, e) => Toggle(view, !view.Open, true);
            sections.Add(view);
            form.Group = view;
            Toggle(view, false, false);
        }

        void Toggle(SectionView view, bool open, bool remember)
        {
            view.Body.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            view.Chevron.RenderTransform = new System.Windows.Media.RotateTransform(open ? 90 : 0);
            view.Header.ToolTip = open ? "Close this section" : "Open this section";
            if (remember) RememberSections();
        }

        /// <summary>Opens or closes every section. <paramref name="remember"/>: keep the choice in ui.json for the next start.</summary>
        public void SetAllSections(bool open, bool remember)
        {
            foreach (SectionView v in sections) Toggle(v, open, false);
            if (remember) RememberSections();
        }

        void RestoreSections()
        {
            var open = Ctx.Prefs == null || Ctx.Prefs.OpenSettingsSections == null ? new List<string>() : Ctx.Prefs.OpenSettingsSections.ToList();
            foreach (SectionView v in sections) Toggle(v, open.Contains(v.Caption), false);
        }

        /// <summary>Opens one section (remembered for the next start) and scrolls it into view. Returns false when there is no such section.</summary>
        public bool OpenSection(string caption)
        {
            SectionView v = sections.FirstOrDefault(x => string.Equals(x.Caption, caption, StringComparison.OrdinalIgnoreCase));
            if (v == null) return false;
            Toggle(v, true, true);
            v.Header.Dispatcher.BeginInvoke(new Action(() => v.Header.BringIntoView()), DispatcherPriority.Loaded);
            return true;
        }

        void RememberSections()
        {
            if (Ctx.Prefs == null || Ctx.IsDemo) return;
            Ctx.Prefs.OpenSettingsSections = sections.Where(v => v.Open).Select(v => v.Caption).ToList();
            Ctx.Prefs.Save();
        }

        // The form's controls (SettingsForm), added to the section being built.
        Grid RowGrid(string label, string hint, FrameworkElement control, double controlWidth = 230) { return form.RowGrid(label, hint, control, controlWidth); }
        void Check(string label, string hint, Func<Settings, bool> get, Action<Settings, bool> set) { form.Check(label, hint, get, set); }
        void Number(string label, string hint, string suffix, double min, double max, bool integer, Func<Settings, double> get, Action<Settings, double> set) { form.Number(label, hint, suffix, min, max, integer, get, set); }
        void Text(string label, string hint, double width, Func<Settings, string> get, Action<Settings, string> set) { form.Text(label, hint, width, get, set); }
        void Choice(string label, string hint, string[] values, string[] names, Func<Settings, string> get, Action<Settings, string> set) { form.Choice(label, hint, values, names, get, set); }
        void Secret(string label, string hint, Func<Settings, string> get, Action<Settings, string> set) { form.Secret(label, hint, get, set); }
        void AddField(SettingsForm.Field f) { form.Add(f); }

        /// <summary>Reads a typed number (see <see cref="SettingsForm.ParseNumber"/>).</summary>
        internal static string ParseNumber(string text, bool integer, out double value) { return SettingsForm.ParseNumber(text, integer, out value); }

        // ------------------------------------------------------------------ stat goals (0.4.1: moved here from the Pets tab)

        List<StatGoal> goalEdit = new List<StatGoal>();
        StackPanel goalRows;
        Button addGoal;
        SettingsForm.Field goalField;

        /// <summary>The goal rows on screen, for the self-test.</summary>
        public int GoalRowCount { get { return goalEdit.Count; } }

        /// <summary>
        /// "Stat goals" (the owner, 2026-11-19: "Stat Goals should be either in gear (which needs collapsible menus) or its own tab in settings"): the ordered goal
        /// list is one field of this form, so it is saved, reverted and marked unsaved like every other setting. The Pets tab only shows the saved goals.
        /// </summary>
        void GoalSection()
        {
            Section(GoalsCaption, "List the stats you want to reach, most important first, with a target (for example Critical Chance 100%, then Double Chance 100%, then Attack Speed 400%). Each goal counts a bit less than the one above it, a stat stops counting once it reaches its target, and real strength (damage and survival) always counts too, so a big gain on a lower goal still beats a tiny gain on the top one. The Pets tab and Auto forge gear use them.");
            // Before the goal list: the goal field's check reads the build chosen here (fields are applied in order).
            Choice("My build", "Ranged or melee decides which of Ranged Damage and Melee Damage counts in the pet pick, the stat weights on the Gear tab and gear comparisons; the other one counts for nothing. Follow my weapon uses the weapon My stats read.",
                new[] { GoalOptions.WeaponAuto, GoalOptions.WeaponRanged, GoalOptions.WeaponMelee }, new[] { "Follow my weapon", "Ranged", "Melee" },
                s => s.Automation.Goals.Weapon, (s, v) => s.Automation.Goals.Weapon = v);
            goalRows = new StackPanel { Margin = new Thickness(0, 0, 0, 6) };
            section.Children.Add(goalRows);
            addGoal = Ui.Button("Add goal", () => { goalEdit.Add(new StatGoal { Stat = FirstUnusedStat(), Target = 100 }); GoalsChanged(); }, "Ghost", "Add a stat goal at the bottom of the list");
            addGoal.HorizontalAlignment = HorizontalAlignment.Left;
            addGoal.MinWidth = 90;
            addGoal.Margin = new Thickness(0, 0, 0, 12);
            section.Children.Add(addGoal);
            goalField = new SettingsForm.Field
            {
                Label = "Stat goals",
                Load = s => { goalEdit = (s.Automation.Goals.Goals ?? new List<StatGoal>()).Where(g => g != null).Select(g => g.Clone()).ToList(); BuildGoalRows(); },
                Apply = s =>
                {
                    foreach (StatGoal g in goalEdit)
                        if (!(g.Target > 0) || double.IsInfinity(g.Target)) return "Stat goals: " + g.Stat + " needs a target above 0%.";
                    var dupe = goalEdit.GroupBy(g => g.Stat, StringComparer.OrdinalIgnoreCase).FirstOrDefault(x => x.Count() > 1);
                    if (dupe != null) return "Stat goals: " + dupe.Key + " is listed twice.";
                    WeaponKind? build = s.Automation.Goals.ChosenWeapon();
                    string useless = build.HasValue ? GoalOptions.OtherDamageStat(build.Value) : null;
                    if (useless != null && goalEdit.Any(g => string.Equals(g.Stat, useless, StringComparison.OrdinalIgnoreCase)))
                        return "Stat goals: " + useless + " does nothing for a " + build.Value.ToString().ToLowerInvariant() + " build. Remove that goal or change My build.";
                    s.Automation.Goals.Goals = goalEdit.Select(g => g.Clone()).ToList();
                    return null;
                }
            };
            AddField(goalField);
            Number("Each goal counts", "How much the next goal counts compared with the one above it. 0.6: the second goal counts 60% of the first, the third 36%.", "of the one above", 0.05, 1, false,
                s => s.Automation.Goals.Step, (s, v) => s.Automation.Goals.Step = v);
            Number("Strength weight", "How much real strength (damage and survival) counts against the goals. 0 ignores strength; 1 makes 1% stronger worth about 1 goal point (gains past doubling do not count).", null, 0, 10, false,
                s => s.Automation.Goals.StrengthWeight, (s, v) => s.Automation.Goals.StrengthWeight = v);
            Check("Also use my goals when Auto forge gear decides to equip or sell", "A slightly weaker item that moves your goals can be kept, and a stronger one that throws a goal stat away is sold.",
                s => s.Automation.Goals.UseForGear, (s, v) => s.Automation.Goals.UseForGear = v);
        }

        string FirstUnusedStat()
        {
            foreach (string n in AnvilAide.Vision.Parse.StatNames) if (!goalEdit.Any(g => string.Equals(g.Stat, n, StringComparison.OrdinalIgnoreCase))) return n;
            return AnvilAide.Vision.Parse.StatNames[0];
        }

        void GoalsChanged()
        {
            BuildGoalRows();
            Touch(goalField);
        }

        void BuildGoalRows()
        {
            goalRows.Children.Clear();
            addGoal.IsEnabled = goalEdit.Count < GoalOptions.MaxGoals;
            if (goalEdit.Count == 0)
            {
                goalRows.Children.Add(Ui.Text("No goals yet: pets are chosen for real strength alone and gear decisions are unchanged. Add a goal to steer them.", "Muted", false, 12.5, true));
                return;
            }
            for (int i = 0; i < goalEdit.Count; i++)
            {
                int index = i;
                StatGoal g = goalEdit[i];
                var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
                var number = Ui.Text((i + 1) + ".", "Muted", true);
                number.Width = 24;
                number.VerticalAlignment = VerticalAlignment.Center;
                row.Children.Add(number);
                var combo = new ComboBox { Width = 200, Margin = new Thickness(0, 0, 8, 0) };
                System.Windows.Automation.AutomationProperties.SetName(combo, "Goal " + (i + 1) + " stat");
                foreach (string n in AnvilAide.Vision.Parse.StatNames) combo.Items.Add(n);
                combo.SelectedItem = AnvilAide.Vision.Parse.StatNames.FirstOrDefault(n => string.Equals(n, g.Stat, StringComparison.OrdinalIgnoreCase));
                combo.SelectionChanged += (s, e) => { if (combo.SelectedItem != null) { g.Stat = (string)combo.SelectedItem; Touch(goalField); } };
                var target = new TextBox { Width = 70, Text = g.Target.ToString("0.##", CultureInfo.InvariantCulture), VerticalAlignment = VerticalAlignment.Center, ToolTip = "Target in percent" };
                System.Windows.Automation.AutomationProperties.SetName(target, "Goal " + (i + 1) + " target");
                target.TextChanged += (s, e) =>
                {
                    double t;
                    g.Target = double.TryParse(target.Text.Trim().TrimEnd('%').Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out t) && t > 0 ? Math.Min(100000, t) : 0;
                    Touch(goalField);
                };
                row.Children.Add(combo);
                row.Children.Add(target);
                var pct = Ui.Text("%", "Muted");
                pct.VerticalAlignment = VerticalAlignment.Center;
                pct.Margin = new Thickness(4, 0, 0, 0);
                row.Children.Add(pct);
                var up = Ui.Button("Up", () => SwapGoals(index, index - 1), "Ghost", "Move this goal up");
                var down = Ui.Button("Down", () => SwapGoals(index, index + 1), "Ghost", "Move this goal down");
                var remove = Ui.Button("Remove", () => { goalEdit.RemoveAt(index); GoalsChanged(); }, "Ghost", "Remove this goal");
                up.IsEnabled = i > 0; down.IsEnabled = i + 1 < goalEdit.Count;
                foreach (Button b in new[] { up, down, remove }) { b.Margin = new Thickness(8, 0, 0, 0); b.MinWidth = 56; row.Children.Add(b); }
                goalRows.Children.Add(row);
            }
        }

        void SwapGoals(int a, int b)
        {
            if (a < 0 || b < 0 || a >= goalEdit.Count || b >= goalEdit.Count) return;
            StatGoal t = goalEdit[a]; goalEdit[a] = goalEdit[b]; goalEdit[b] = t;
            GoalsChanged();
        }

        TextBlock gpuStatus;

        /// <summary>
        /// "BlueStacks GPU": which NVIDIA GPU every BlueStacks instance runs on. The box is editable (any text matched against the GPUs' names)
        /// and offers Off plus the detected GPUs. The status line is a read-only check; the pin itself is applied before each instance start.
        /// </summary>
        void GpuSection()
        {
            Section("BLUESTACKS GPU", "Every BlueStacks instance is pinned to this NVIDIA GPU (Windows' per-app GPU choice, the NVIDIA OpenGL choice and BlueStacks' dedicated-GPU flag) each time Anvil Aide starts one. A running instance is never touched: the pin applies at its next start.");
            var combo = new ComboBox { Width = 230, IsEditable = true };
            combo.Items.Add(BlueStacksGpuPin.OffLabel);
            combo.Items.Add(BlueStacksGpuPin.DefaultTarget);
            // NVAPI enumeration can be slow with a bad driver, so the detected GPUs are added from a background task.
            Task.Run(() => BlueStacksGpuPin.DetectedGpuNames()).ContinueWith(t =>
            {
                if (t.IsFaulted || t.Result == null) return;
                var names = t.Result;
                Ctx.Dispatcher.BeginInvoke(new Action(() =>
                {
                    foreach (string n in names) if (!combo.Items.Contains(n)) combo.Items.Add(n);
                }));
            });
            var field = new SettingsForm.Field
            {
                Label = "BlueStacks GPU",
                Load = s =>
                {
                    combo.Text = BlueStacksGpuPin.IsOff(s.BlueStacksGpu) ? BlueStacksGpuPin.OffLabel : s.BlueStacksGpu;
                    RefreshGpuStatus(s.BlueStacksGpu);
                },
                Apply = s => { s.BlueStacksGpu = BlueStacksGpuPin.IsOff(combo.Text) ? BlueStacksGpuPin.OffValue : combo.Text.Trim(); return null; }
            };
            combo.AddHandler(System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent, new TextChangedEventHandler((s, e) => Touch(field)));
            combo.SelectionChanged += (s, e) => Touch(field);
            RowGrid("NVIDIA GPU for BlueStacks", "Part of the GPU's name, for example RTX 3070. Pick Off to leave the GPU alone.", combo, 246);
            gpuStatus = Ui.Text("", "Muted", false, 12, true);
            gpuStatus.Margin = new Thickness(0, 0, 0, 4);
            section.Children.Add(gpuStatus);
            AddField(field);
        }

        void RefreshGpuStatus(string target)
        {
            if (gpuStatus == null) return;
            gpuStatus.Text = "BlueStacks GPU: checking...";
            Task.Run(() => BlueStacksGpuPin.CheckStatus(target).Summary).ContinueWith(t =>
            {
                string text = t.IsFaulted ? "BlueStacks GPU: could not be checked." : t.Result;
                Ctx.Dispatcher.BeginInvoke(new Action(() => { if (gpuStatus != null) gpuStatus.Text = text; }));
            });
        }

        void BuildFields()
        {
            GoalSection();

            Section("NOTIFICATIONS", "Optional. Messages go only to the address you enter here.");
            Text("ntfy server", "Leave as is to use ntfy.sh.", 220, s => s.Automation.Notify.NtfyServer, (s, v) => s.Automation.Notify.NtfyServer = v);
            Text("ntfy topic", "Empty turns ntfy off. Anyone who knows the topic can read the messages, so make it hard to guess.", 220, s => s.Automation.Notify.NtfyTopic, (s, v) => s.Automation.Notify.NtfyTopic = v);
            Secret("Discord webhook", "A secret link. It is stored in settings.json and in exports (which are password protected).", s => s.Automation.Notify.DiscordWebhook, (s, v) => s.Automation.Notify.DiscordWebhook = v);
            Check("Needs you (attention)", null, s => s.Automation.Notify.OnAttention, (s, v) => s.Automation.Notify.OnAttention = v);
            Check("Refused to tap something risky", null, s => s.Automation.Notify.OnGemRisk, (s, v) => s.Automation.Notify.OnGemRisk = v);
            Check("Research started", null, s => s.Automation.Notify.OnResearchStarted, (s, v) => s.Automation.Notify.OnResearchStarted = v);
            Check("Eggs started", null, s => s.Automation.Notify.OnEggsStarted, (s, v) => s.Automation.Notify.OnEggsStarted = v);
            Check("Round finished", null, s => s.Automation.Notify.OnRoundDone, (s, v) => s.Automation.Notify.OnRoundDone = v);
            Check("Daily reset reminder", null, s => s.Automation.Notify.OnDailyReset, (s, v) => s.Automation.Notify.OnDailyReset = v);
            Check("Inactive clan members found", null, s => s.Automation.Notify.OnInactiveMembers, (s, v) => s.Automation.Notify.OnInactiveMembers = v);

            Section("THIS WINDOW");
            Choice("Colours", "Follow Windows uses its light or dark app mode.", new[] { "auto", "light", "dark" }, new[] { "Follow Windows", "Light", "Dark" },
                s => Ctx.Prefs.Theme, (s, v) => Ctx.Prefs.Theme = v);
            Check("Closing the window keeps Anvil Aide running in the tray", "Use the tray icon's Exit to quit.", s => Ctx.Prefs.CloseToTray, (s, v) => Ctx.Prefs.CloseToTray = v);
            Check("Minimising hides the window to the tray", null, s => Ctx.Prefs.MinimizeToTray, (s, v) => Ctx.Prefs.MinimizeToTray = v);

            Section("ROUNDS", "A round runs every task that is due, then waits for the next timer.");
            Check("Start automatically when Anvil Aide opens", null, s => s.Automation.Rounds.AutoStart, (s, v) => s.Automation.Rounds.AutoStart = v);
            Check("Close the BlueStacks instance between rounds", "Only this instance is closed, and only when the next timer is far enough away. It is closed gracefully, never forced.", s => s.Automation.Rounds.CloseBetweenRounds, (s, v) => s.Automation.Rounds.CloseBetweenRounds = v);
            Check("Reopen it automatically when something is due", "Off: you get a notification instead and open it yourself.", s => s.Automation.Rounds.ReopenAutomatically, (s, v) => s.Automation.Rounds.ReopenAutomatically = v);
            Number("Minimum gap before closing", "Closing is skipped when the next timer is nearer than this.", "minutes", 5, 240, true, s => s.Automation.Rounds.MinCloseGapMinutes, (s, v) => s.Automation.Rounds.MinCloseGapMinutes = (int)v);
            Number("I'm playing pause length", "The default for the phone button; the header offers 30, 60 and 120.", "minutes", 5, 720, true, s => s.Automation.Rounds.PauseMinutes, (s, v) => s.Automation.Rounds.PauseMinutes = (int)v);
            Number("Recheck interval", "How often a task with no timer of its own is looked at again.", "minutes", 5, 360, true, s => s.Automation.Rounds.RecheckMinutes, (s, v) => s.Automation.Rounds.RecheckMinutes = (int)v);
            Number("Random wait after a timer ends, at least", "When a timer ends (an egg, research, the forge, a chore's next run, the daily reset), Anvil Aide waits a random time between these two values before it acts, so it does not act at the same second every time. 0 and 0: act at once. Run now is never delayed.", "minutes", 0, RoundOptions.RandomDelayLimitMinutes, true, s => s.Automation.Rounds.RandomDelayMinMinutes, (s, v) => s.Automation.Rounds.RandomDelayMinMinutes = (int)v);
            Number("Random wait after a timer ends, at most", "A higher value spreads the actions more; eggs then hatch a little later on average.", "minutes", 0, RoundOptions.RandomDelayLimitMinutes, true, s => s.Automation.Rounds.RandomDelayMaxMinutes, (s, v) => s.Automation.Rounds.RandomDelayMaxMinutes = (int)v);

            Section("SAFETY");
            var gem = new Border { Margin = new Thickness(0, 0, 0, 12), Padding = new Thickness(12, 8, 12, 8), CornerRadius = new CornerRadius(6) };
            Ui.Ref(gem, Border.BackgroundProperty, "GoodBg");
            gem.Child = Ui.Text("Anvil Aide never spends pink gems (diamonds). There is no setting for it and there never will be one.", "Good", true, 12.5, true);
            section.Children.Add(gem);
            Check("Dry run", "Log every tap Anvil Aide would make, but send nothing to the game. Use it to watch what a new option would do.", s => s.Automation.DryRun, (s, v) => s.Automation.DryRun = v);
            Check("Passive watch", "While idle with the game open, read the screen (never tap): a forged item gets compared with your equipped piece, an opponent's profile gets PvP odds.", s => s.Automation.PassiveWatch, (s, v) => s.Automation.PassiveWatch = v);
            Check("Close the game's announcements", "When the game shows an info popup with a single Okay button and nothing to buy (a giveaway, news), tap Okay. Any other popup is left alone.", s => s.Automation.CloseAnnouncements, (s, v) => s.Automation.CloseAnnouncements = v);
            Check("Randomize task order", "Each round runs its due tasks in a new random order instead of the same order every time. My stats still runs before the tasks that need your stats (PvP, Pets, Auto forge gear, Clan), and the I'm playing pause works as always.", s => s.Automation.RandomizeTaskOrder, (s, v) => s.Automation.RandomizeTaskOrder = v);

            Section("ADVANCED CONNECTION", "Leave these alone unless the connection check cannot find BlueStacks' adb or the instance's port.");
            Text("ADB program", "Full path of HD-Adb.exe. Empty finds it next to BlueStacks.", 300, s => s.AdbPath, (s, v) => s.AdbPath = v);
            Number("ADB port override", "0 reads the instance's port from BlueStacks' configuration.", null, 0, 65535, true, s => s.PortOverride, (s, v) => s.PortOverride = (int)v);
            Number("Private adb server port", "Anvil Aide's own adb server, so it never disturbs other tools. 5037 is not allowed.", null, 1024, 65535, true, s => s.AdbServerPort, (s, v) => s.AdbServerPort = (int)v);

            GpuSection();
        }

        // ------------------------------------------------------------------ loading and saving

        public override void Shown()
        {
            base.Shown();
            ShowFirstRun();
        }

        public void ShowFirstRun()
        {
            if (!Ctx.HasHost) return;
            bool first = string.IsNullOrEmpty(Ctx.Host.GetSettings().InstanceId);
            Get<Border>("FirstRunNote").Visibility = first ? Visibility.Visible : Visibility.Collapsed;
            var card = Get<Border>("InstanceCard");
            if (first) { Ui.Ref(card, Border.BorderBrushProperty, "Accent"); card.BorderThickness = new Thickness(2); }
            else { Ui.Ref(card, Border.BorderBrushProperty, "Border"); card.BorderThickness = new Thickness(1); }
        }

        public override void Reload()
        {
            if (!Ctx.HasHost) return;
            if (dirty) return;
            Settings s = Ctx.Host.GetSettings();
            string signature = Json.Serialize(s) + "|" + Json.Serialize(Ctx.Prefs);
            if (signature == loadedSignature) return;
            loadedSignature = signature;
            foreach (SectionView v in sections) v.Changed.Visibility = Visibility.Collapsed;
            instanceTouched = false;
            loading = true;
            try
            {
                form.Load(s);
                LoadInstances(false);
                SelectInstance(s.InstanceId);
            }
            finally { loading = false; }
            Txt("SettingsDirty").Text = "";
            ShowFirstRun();
            // First run with an obvious instance pre-selected: it still has to be saved.
            if (string.IsNullOrEmpty(s.InstanceId) && SelectedInstanceId().Length > 0) { instanceTouched = true; MarkDirty(); }
        }

        void LoadInstances(bool announce)
        {
            try { instances = Ctx.Host.ListInstances() ?? new List<InstanceChoice>(); }
            catch (Exception ex) { Log.Warn("Listing instances failed: " + ex.Message); instances = new List<InstanceChoice>(); }
            string current = SelectedInstanceId();
            bool wasLoading = loading;
            loading = true;
            var combo = Get<ComboBox>("InstancePicker");
            combo.Items.Clear();
            foreach (InstanceChoice i in instances)
            {
                var notes = new List<string>();
                notes.Add(i.Running ? "running" : "closed");
                if (i.HasGame == true) notes.Add("Forge Master installed");
                if (!i.AdbEnabled) notes.Add("ADB is off");
                combo.Items.Add(new ComboBoxItem { Content = (string.IsNullOrEmpty(i.DisplayName) ? i.Id : i.DisplayName) + "   (" + i.Id + ")   ·   " + string.Join(", ", notes), Tag = i.Id });
            }
            var withGame = instances.Where(i => i.HasGame == true).ToList();
            suggestedInstance = withGame.Count == 1 ? withGame[0].Id : null;
            SelectInstance(current);
            loading = wasLoading;

            var hint = Txt("InstanceHint");
            if (instances.Count == 0) hint.Text = "No BlueStacks instances were found. Is BlueStacks 5 installed? Open it once, then press Refresh.";
            else hint.Text = instances.Count + " instance" + (instances.Count == 1 ? "" : "s") + " found." + (suggestedInstance != null ? " Forge Master is installed in " + instances.First(i => i.Id == suggestedInstance).DisplayName + "." : "");
            if (announce) Ctx.SetStatus("Found " + instances.Count + " BlueStacks instance" + (instances.Count == 1 ? "" : "s") + ".");
        }

        string SelectedInstanceId()
        {
            var item = Get<ComboBox>("InstancePicker").SelectedItem as ComboBoxItem;
            return item == null ? "" : (string)item.Tag;
        }

        void SelectInstance(string id)
        {
            var combo = Get<ComboBox>("InstancePicker");
            if (string.IsNullOrEmpty(id)) id = suggestedInstance;   // first run: pre-select the obvious one; the user still presses Save
            int index = -1;
            for (int i = 0; i < combo.Items.Count; i++)
                if (string.Equals((string)((ComboBoxItem)combo.Items[i]).Tag, id, StringComparison.OrdinalIgnoreCase)) index = i;
            if (index < 0 && !string.IsNullOrEmpty(id))
            {
                combo.Items.Add(new ComboBoxItem { Content = id + "   (not found on this PC)", Tag = id });
                index = combo.Items.Count - 1;
            }
            combo.SelectedIndex = index;
        }

        public override bool SavePending()
        {
            if (!dirty) return true;
            if (!Ctx.HasHost) return false;
            try
            {
                Settings s = Ctx.Host.GetSettings();
                var failed = new List<SettingsForm.Field>();
                var errors = form.Apply(s, null, failed);
                foreach (SettingsForm.Field f in failed) { var v = f.Group as SectionView; if (v != null) Toggle(v, true, false); }
                if (errors.Count > 0)
                {
                    Ctx.SetStatus(errors[0], true);
                    MessageBox.Show(Ctx.Window, string.Join("\n", errors.Take(6)), "Settings not saved", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return false;
                }
                if (instanceTouched) s.InstanceId = SelectedInstanceId();
                var r = Ctx.Host.SaveSettings(s);
                if (r == null || !r.Ok) { Ctx.SetStatus(r == null ? "Could not save settings." : r.Message, true); return false; }
                Ctx.Prefs.Normalize();
                Ctx.Prefs.Save();
                Ctx.PrefsChanged("all");
                dirty = false;
                loadedSignature = null;
                Ctx.SetStatus(r.Message ?? "Settings saved.");
                Reload();
                return true;
            }
            catch (Exception ex)
            {
                Log.Error("Saving settings failed", ex);
                Ctx.SetStatus(ex.Message, true);
                return false;
            }
        }

        // ------------------------------------------------------------------ connection check

        void CheckConnection()
        {
            if (!Ctx.HasHost || Ctx.CheckingConnection) return;
            string id = SelectedInstanceId();
            if (string.IsNullOrEmpty(id)) { Ctx.SetStatus("Choose an instance first.", true); return; }
            try
            {
                // The check works on the saved settings, so save just the connection fields (other edits stay pending).
                Settings s = Ctx.Host.GetSettings();
                bool changed = !string.Equals(s.InstanceId, id, StringComparison.OrdinalIgnoreCase);
                foreach (SettingsForm.Field f in fields.Where(f => f.Touched && (f.Label == "ADB program" || f.Label == "ADB port override" || f.Label == "Private adb server port")))
                {
                    string error = f.Apply(s);
                    if (error != null) { Ctx.SetStatus(error, true); return; }
                }
                s.InstanceId = id;
                var saved = Ctx.Host.SaveSettings(s);
                if (saved == null || !saved.Ok) { Ctx.SetStatus(saved == null ? "Could not save the instance." : saved.Message, true); return; }
                if (changed) ShowFirstRun();
            }
            catch (Exception ex) { Ctx.SetStatus(ex.Message, true); return; }

            Ctx.CheckingConnection = true;
            var button = Get<Button>("CheckConnection");
            button.IsEnabled = false;
            Get<ComboBox>("InstancePicker").IsEnabled = false;
            Get<Grid>("CheckArea").Visibility = Visibility.Visible;
            Txt("CheckTitle").Text = "Checking...";
            Ui.Ref(Txt("CheckTitle"), TextBlock.ForegroundProperty, "Text");
            Get<StackPanel>("ConnectionLines").Children.Clear();
            AddLine(null, "Looking for the instance and taking one screenshot (no taps)...");
            Ctx.SetStatus("Checking the connection (read only, nothing is tapped).");
            var host = Ctx.Host;
            Task.Run(() => host.CheckConnection()).ContinueWith(t =>
            {
                Ctx.Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (t.IsFaulted || t.IsCanceled)
                    {
                        Exception ex = t.Exception == null ? null : t.Exception.GetBaseException();
                        Log.Error("Connection check crashed", ex ?? new Exception("cancelled"));
                        Get<StackPanel>("ConnectionLines").Children.Clear();
                        Txt("CheckTitle").Text = "The check failed: " + (ex == null ? "cancelled" : ex.Message);
                        Ui.Ref(Txt("CheckTitle"), TextBlock.ForegroundProperty, "Bad");
                        FinishCheck();
                        return;
                    }
                    try
                    {
                        if (t.Result == null) throw new InvalidOperationException("The engine returned no report.");
                        ShowReport(t.Result);
                    }
                    catch (Exception ex)
                    {
                        // Never leave the page stuck in "checking": Restart is blocked while a check is marked as running.
                        Log.Error("Showing the connection report failed", ex);
                        Get<StackPanel>("ConnectionLines").Children.Clear();
                        Txt("CheckTitle").Text = "The check failed: " + ex.Message;
                        Ui.Ref(Txt("CheckTitle"), TextBlock.ForegroundProperty, "Bad");
                        FinishCheck();
                    }
                }));
            });
        }

        void FinishCheck()
        {
            Ctx.CheckingConnection = false;
            Get<Button>("CheckConnection").IsEnabled = true;
            Get<ComboBox>("InstancePicker").IsEnabled = true;
        }

        void AddLine(bool? ok, string text)
        {
            var row = new Grid { Margin = new Thickness(0, 0, 0, 3) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var icon = Ui.Text(ok == true ? "✓" : ok == false ? "✗" : "•", ok == true ? "Good" : ok == false ? "Bad" : "Muted", true, 14);
            icon.VerticalAlignment = VerticalAlignment.Top;
            var t = Ui.Text(text, ok == false ? "Text" : "Muted", false, 12.5, true);
            t.VerticalAlignment = VerticalAlignment.Top;
            Grid.SetColumn(t, 1);
            row.Children.Add(icon); row.Children.Add(t);
            Get<StackPanel>("ConnectionLines").Children.Add(row);
        }

        void ShowReport(ConnectionReport r)
        {
            var title = Txt("CheckTitle");
            title.Text = r.Message;
            Ui.Ref(title, TextBlock.ForegroundProperty, r.Ok ? "Good" : "Bad");
            Get<StackPanel>("ConnectionLines").Children.Clear();

            var steps = new List<Tuple<bool?, string>>();
            steps.Add(Tuple.Create<bool?, string>(r.BlueStacksFound, r.BlueStacksFound ? "BlueStacks 5 was found." : "BlueStacks' configuration was not found. Is BlueStacks 5 installed?"));
            if (r.BlueStacksFound)
            {
                string name = string.IsNullOrEmpty(r.InstanceName) ? r.InstanceId : r.InstanceName + " (" + r.InstanceId + ")";
                steps.Add(Tuple.Create<bool?, string>(!string.IsNullOrEmpty(r.InstanceId), string.IsNullOrEmpty(r.InstanceId) ? "No instance was chosen." : "Instance " + name + (r.InstanceRunning ? " is running." : " is not running. Open it, then check again.")));
                steps.Add(Tuple.Create<bool?, string>(r.AdbEnabled, r.AdbEnabled ? "ADB is switched on in this instance." : "ADB is off. In BlueStacks: Settings, Advanced, turn on Android Debug Bridge, then restart the instance."));
                steps.Add(Tuple.Create<bool?, string>(r.Port != 0, r.Port != 0 ? "ADB port " + r.Port + "." : "No ADB port was found for this instance."));
            }
            bool shot = r.RawWidth > 0 && r.RawHeight > 0;
            steps.Add(Tuple.Create<bool?, string>(shot, shot ? "Screenshot received: " + r.RawWidth + " x " + r.RawHeight + " in " + r.CaptureMs + " ms (" + r.CaptureMethod + ")." : "No screenshot could be taken."));
            if (shot) steps.Add(Tuple.Create<bool?, string>(r.Normalised, r.Normalised ? "Portrait view, " + (r.RawWidth == 1080 && r.RawHeight == 1920 ? "already 1080 x 1920." : "scaled to 1080 x 1920.") : "The game must be in its portrait (phone) view; this is not it."));
            foreach (string n in r.Notes) steps.Add(Tuple.Create<bool?, string>(null, n));

            if (revealTimer != null) revealTimer.Stop();
            int index = 0;
            revealTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(130) };
            revealTimer.Tick += (s, e) =>
            {
                if (index < steps.Count) { AddLine(steps[index].Item1, steps[index].Item2); index++; return; }
                revealTimer.Stop();
                FinishCheck();
                Ctx.SetStatus(r.Ok ? "Connected. Read-only check complete: no input was sent." : r.Message, !r.Ok);
            };
            if (r.Frame != null)
            {
                try
                {
                    Get<Image>("CheckPreview").Source = Ui.FrameImage(r.Frame, 400);
                    Txt("CheckPreviewHint").Visibility = Visibility.Collapsed;
                }
                catch (Exception ex) { Log.Warn("Preview failed: " + ex.Message); }
            }
            revealTimer.Start();
        }
    }
}
