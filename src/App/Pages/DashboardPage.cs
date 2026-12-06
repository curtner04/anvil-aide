using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AnvilAide.Core;
using AnvilAide.Remote;
using AnvilAide.Tasks;

namespace AnvilAide.App
{
    /// <summary>Task cards (toggle, countdown, last result, Run now), the instance, research and egg summaries and the latest screen.</summary>
    public sealed class DashboardPage : PageBase
    {
        const string Xaml = """
<ScrollViewer xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" VerticalScrollBarVisibility="Auto" Padding="0,0,8,0">
 <Grid>
  <Grid.ColumnDefinitions><ColumnDefinition Width="*"/><ColumnDefinition Width="14"/><ColumnDefinition Width="292"/></Grid.ColumnDefinitions>
  <StackPanel Grid.Column="0">
   <TextBlock Text="TASKS" Style="{DynamicResource Cap}"/>
   <StackPanel x:Name="TaskList"/>
   <TextBlock x:Name="TaskHint" Style="{DynamicResource MutedText}" Margin="2,2,0,0" FontSize="12" Text="Switch a task off to skip it in every round. Run now queues it immediately (it still respects I'm playing). Click a task's name or its arrow to see and change its settings."/>
  </StackPanel>
  <StackPanel Grid.Column="2">
   <Border Style="{DynamicResource CardBorder}">
    <StackPanel>
     <TextBlock Text="BLUESTACKS INSTANCE" Style="{DynamicResource Cap}"/>
     <Grid>
      <Grid.ColumnDefinitions><ColumnDefinition Width="*"/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions>
      <StackPanel><TextBlock x:Name="InstanceName" Style="{DynamicResource H2}" TextTrimming="CharacterEllipsis"/><TextBlock x:Name="InstanceDetail" Style="{DynamicResource MutedText}" FontSize="12"/></StackPanel>
      <Border x:Name="InstancePill" Grid.Column="1" CornerRadius="10" Padding="9,2" VerticalAlignment="Top"><TextBlock x:Name="InstanceState" FontSize="11" FontWeight="SemiBold"/></Border>
     </Grid>
     <StackPanel Orientation="Horizontal" Margin="0,10,0,0"><Button x:Name="OpenInstance" Content="Open" Margin="0,0,8,0" MinWidth="70"/><Button x:Name="CloseInstance" Content="Close" MinWidth="70" ToolTip="Closes only the instance chosen in Settings"/></StackPanel>
    </StackPanel>
   </Border>
   <Border Style="{DynamicResource CardBorder}">
    <StackPanel>
     <TextBlock Text="NEXT ROUND" Style="{DynamicResource Cap}"/>
     <TextBlock x:Name="NextRound" Style="{DynamicResource H2}"/>
     <TextBlock x:Name="NextRoundDetail" Style="{DynamicResource MutedText}" FontSize="12"/>
     <TextBlock Text="RESEARCH" Style="{DynamicResource Cap}" Margin="0,14,0,6"/>
     <TextBlock x:Name="ResearchLine" TextWrapping="Wrap" FontWeight="SemiBold"/>
     <TextBlock x:Name="ResearchDetail" Style="{DynamicResource MutedText}" FontSize="12"/>
     <TextBlock Text="EGGS" Style="{DynamicResource Cap}" Margin="0,14,0,6"/>
     <TextBlock x:Name="EggLeft" TextWrapping="Wrap"/>
     <TextBlock x:Name="EggRight" TextWrapping="Wrap" Margin="0,2,0,0"/>
     <TextBlock x:Name="EggNote" Style="{DynamicResource MutedText}" FontSize="12"/>
     <TextBlock x:Name="AnnounceCap" Text="GAME ANNOUNCEMENTS" Style="{DynamicResource Cap}" Margin="0,14,0,6" Visibility="Collapsed"/>
     <TextBlock x:Name="AnnounceLine" TextWrapping="Wrap" Visibility="Collapsed"/>
     <TextBlock x:Name="AnnounceNote" Text="Closed with Okay. The picture of each one is saved in diagnostics." Style="{DynamicResource MutedText}" FontSize="12" Visibility="Collapsed"/>
    </StackPanel>
   </Border>
   <Border Style="{DynamicResource CardBorder}">
    <StackPanel>
     <TextBlock Text="LATEST SCREEN" Style="{DynamicResource Cap}"/>
     <Border CornerRadius="6" ClipToBounds="True" Background="{DynamicResource Input}" HorizontalAlignment="Center">
      <Grid><Image x:Name="LatestFrame" Stretch="Uniform" MaxHeight="340" RenderOptions.BitmapScalingMode="HighQuality"/><TextBlock x:Name="FrameHint" Text="No screenshot yet" Style="{DynamicResource MutedText}" HorizontalAlignment="Center" VerticalAlignment="Center" Margin="40,60"/></Grid>
     </Border>
     <TextBlock x:Name="FrameAge" Style="{DynamicResource MutedText}" FontSize="12" Margin="0,6,0,0" HorizontalAlignment="Center"/>
    </StackPanel>
   </Border>
  </StackPanel>
 </Grid>
</ScrollViewer>
""";

        sealed class TaskCard
        {
            public string Id;
            public Border Card;
            public CheckBox Switch;
            public TextBlock Name, Result, Due, Unsaved;
            public Button Run;
            public Border RunningPill;
            public Button Info;
            /// <summary>The last result as one line, and with the task's detail; a click on the line shows the whole note, wrapped.</summary>
            public string Short = "", Full = "";
            public bool Expanded;
            /// <summary>0.5.1: the arrow that opens the card, and the task's own settings under its row.</summary>
            public Button Chevron;
            public System.Windows.Shapes.Path Arrow;
            public StackPanel Body;
            public Border SaveBar;
            public bool Open { get { return Body.Visibility == Visibility.Visible; } }
            /// <summary>Eggs only: the pet scan, which has no card of its own since 0.5.1 (the owner: "The 'Pets' task can go under the 'Eggs' task").</summary>
            public Button ScanPets;
            public TextBlock PetResult;
        }

        /// <summary>Tasks without a card of their own: the pet scan lives on the Eggs card.</summary>
        static bool Hidden(string id) { return id == TaskIds.Pets; }

        /// <summary>The card a task's settings are on (the pet scan's are on the Eggs card).</summary>
        static string CardOf(string id) { return id == TaskIds.Pets ? TaskIds.Eggs : id; }

        const string ChevronTemplate = """
<ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="Button">
 <Border x:Name="Box" Width="22" Height="22" CornerRadius="5" BorderThickness="1" BorderBrush="Transparent" Background="Transparent">
  <ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center"/>
 </Border>
 <ControlTemplate.Triggers>
  <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="Box" Property="Background" Value="{DynamicResource BtnBg}"/></Trigger>
  <Trigger Property="IsKeyboardFocused" Value="True"><Setter TargetName="Box" Property="BorderBrush" Value="{DynamicResource AccentText}"/></Trigger>
 </ControlTemplate.Triggers>
</ControlTemplate>
""";

        /// <summary>
        /// The task's note on its card: one trimmed line, or (after a click) the whole note wrapped over as many lines as it needs, with the task's detail.
        /// The owner, 2026-11-14: "the notes here aren't fully visible and I have no way of knowing what they say". The hover tooltip wraps too (a plain string
        /// tooltip is one line that runs off the screen).
        /// </summary>
        static void ShowResult(TaskCard c)
        {
            bool longer = c.Full != c.Short || c.Short.Length > 60;
            c.Result.Text = c.Expanded ? c.Full : c.Short;
            c.Result.TextWrapping = c.Expanded ? TextWrapping.Wrap : TextWrapping.NoWrap;
            c.Result.TextTrimming = c.Expanded ? TextTrimming.None : TextTrimming.CharacterEllipsis;
            c.Result.Cursor = longer || c.Expanded ? System.Windows.Input.Cursors.Hand : null;
            string tip = c.Expanded ? "Click to fold the note back to one line." : c.Full + (longer ? "\n\nClick the line to show the whole note here." : "");
            c.Result.ToolTip = new ToolTip { Content = new TextBlock { Text = tip, TextWrapping = TextWrapping.Wrap, MaxWidth = 560 } };
            // the whole note for screen readers and UI Automation, whatever is shown
            System.Windows.Automation.AutomationProperties.SetHelpText(c.Result, c.Full ?? "");
        }

        /// <summary>The Dashboard's task switches, for the self-test: task id to its switch.</summary>
        public IDictionary<string, CheckBox> Switches { get { return cards.ToDictionary(k => k.Key, k => k.Value.Switch); } }

        /// <summary>How many task on/off commands the switches have sent (self-test: a refresh must not add to it).</summary>
        public int SwitchCommands { get; private set; }

        /// <summary>The Dashboard's task rows, for the self-test: task id to its info button.</summary>
        public IDictionary<string, Button> InfoButtons { get { return cards.ToDictionary(k => k.Key, k => k.Value.Info); } }

        const string InfoTemplate = """
<ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="Button">
 <Border x:Name="Dot" Width="18" Height="18" CornerRadius="9" BorderThickness="1" Background="Transparent" BorderBrush="{DynamicResource Muted}">
  <TextBlock Text="i" FontSize="11" FontWeight="SemiBold" FontStyle="Italic" Foreground="{DynamicResource Muted}" HorizontalAlignment="Center" VerticalAlignment="Center" Margin="0,-1,0,0"/>
 </Border>
 <ControlTemplate.Triggers>
  <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="Dot" Property="BorderBrush" Value="{DynamicResource AccentText}"/></Trigger>
  <Trigger Property="IsKeyboardFocused" Value="True"><Setter TargetName="Dot" Property="BorderBrush" Value="{DynamicResource AccentText}"/><Setter TargetName="Dot" Property="BorderThickness" Value="2"/></Trigger>
 </ControlTemplate.Triggers>
</ControlTemplate>
""";

        /// <summary>A small round "i" button that shows one sentence under itself on click (a popup that closes on Escape, a second click or a click elsewhere).</summary>
        static Button MakeInfoButton(string taskId, string taskName)
        {
            string sentence = TaskInfo.For(taskId);
            var b = new Button
            {
                Template = (ControlTemplate)System.Windows.Markup.XamlReader.Parse(InfoTemplate),
                Width = 18, Height = 18, Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(0),
                VerticalAlignment = VerticalAlignment.Center, Cursor = System.Windows.Input.Cursors.Hand, Focusable = true, ToolTip = sentence
            };
            System.Windows.Automation.AutomationProperties.SetName(b, "What " + taskName + " does");
            System.Windows.Automation.AutomationProperties.SetHelpText(b, sentence);

            var label = Ui.Text(sentence, "Text", false, 12, true);
            label.MaxWidth = 300;
            var box = new Border { Padding = new Thickness(10, 8, 10, 8), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Child = label };
            Ui.Ref(box, Border.BackgroundProperty, "Card2");
            Ui.Ref(box, Border.BorderBrushProperty, "Border");
            var popup = new System.Windows.Controls.Primitives.Popup
            {
                PlacementTarget = b, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom, StaysOpen = false,
                AllowsTransparency = true, Child = box, VerticalOffset = 4
            };
            DateTime closedAt = DateTime.MinValue;
            popup.Closed += (s, e) => closedAt = DateTime.UtcNow;
            // A click on the button while the popup is open first closes it (click elsewhere); do not reopen it straight away.
            b.Click += (s, e) =>
            {
                if (popup.IsOpen) popup.IsOpen = false;
                else if ((DateTime.UtcNow - closedAt).TotalMilliseconds > 250)
                {
                    // A popup is its own window and is not in the page's tree, so it may not find the theme: take the brushes from the button.
                    var card = b.TryFindResource("Card2") as Brush; if (card != null) box.Background = card;
                    var edge = b.TryFindResource("Border") as Brush; if (edge != null) box.BorderBrush = edge;
                    var ink = b.TryFindResource("Text") as Brush; if (ink != null) label.Foreground = ink;
                    popup.IsOpen = true;
                }
            };
            // A sentence left open must not float over another page, and a task without a sentence gets no button.
            b.IsVisibleChanged += (s, e) => { if (!b.IsVisible) popup.IsOpen = false; };
            if (string.IsNullOrEmpty(sentence)) b.Visibility = Visibility.Collapsed;
            b.PreviewKeyDown += (s, e) => { if (e.Key == System.Windows.Input.Key.Escape && popup.IsOpen) { popup.IsOpen = false; e.Handled = true; } };
            b.Tag = popup;
            return b;
        }

        readonly Dictionary<string, TaskCard> cards = new Dictionary<string, TaskCard>();
        DateTime lastFrameFetch = DateTime.MinValue;
        bool fetching;
        long frameMs;
        /// <summary>The task settings on the cards (0.5.1). An edit marks its card unsaved until Save on that card (or Restart, which saves every card).</summary>
        readonly SettingsForm form = new SettingsForm();
        string loadedSignature;

        public DashboardPage(UiContext ctx) : base(ctx)
        {
            Root = Ui.Load(Xaml);
            form.Edited = f => { var c = f.Group as TaskCard; if (c != null) ShowUnsaved(c); };
            form.Ready = true;
            Get<Button>("OpenInstance").Click += (s, e) => Ctx.Run(RemoteCommands.OpenInstance);
            Get<Button>("CloseInstance").Click += (s, e) =>
            {
                string name = Ctx.Status == null ? "" : Ctx.Status.InstanceName;
                if (MessageBox.Show(Ctx.Window, "Close the BlueStacks instance" + (string.IsNullOrEmpty(name) ? "" : " \"" + name + "\"") + "?\n\nOnly the instance chosen in Settings is closed. A running task finishes first.", "Close instance", MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK)
                    Ctx.Run(RemoteCommands.CloseInstance);
            };
        }

        public override string Title { get { return "Dashboard"; } }
        public override string[] RequiredNames
        {
            get { return new[] { "TaskList", "InstanceName", "InstanceState", "OpenInstance", "CloseInstance", "NextRound", "ResearchLine", "EggLeft", "EggRight", "LatestFrame", "FrameAge" }; }
        }

        public override void Reload() { Tick(); }

        /// <summary>A task card holds settings edits that are not saved yet.</summary>
        public override bool Dirty { get { return form.Fields.Any(f => f.Touched); } }

        /// <summary>For the self-test: the settings fields on the cards, a card's settings panel, and whether it is open.</summary>
        public int CardFieldCount { get { return form.Fields.Count; } }
        public FrameworkElement CardBody(string id) { TaskCard c; return cards.TryGetValue(CardOf(id), out c) ? c.Body : null; }
        public bool IsCardOpen(string id) { TaskCard c; return cards.TryGetValue(CardOf(id), out c) && c.Open; }
        public Button ScanPetsButton { get { TaskCard c; return cards.TryGetValue(TaskIds.Eggs, out c) ? c.ScanPets : null; } }

        public override void Tick()
        {
            RemoteStatus s = Ctx.Status;
            if (s == null) return;
            DateTime now = Ctx.NowUtc;
            UpdateTasks(s, now);
            LoadSettings(false);
            UpdateInstance(s);
            UpdateNext(s, now);
            UpdateKnowledge(now);
            MaybeFetchFrame(s);
            UpdateFrameAge(now);
        }

        // ------------------------------------------------------------------ tasks

        void UpdateTasks(RemoteStatus s, DateTime now)
        {
            var list = Get<StackPanel>("TaskList");
            var seen = new HashSet<string>();
            int index = 0;
            RemoteTask pets = null;
            foreach (RemoteTask t in s.Tasks)
            {
                if (Hidden(t.Id)) { if (t.Id == TaskIds.Pets) pets = t; continue; }
                seen.Add(t.Id);
                TaskCard c;
                if (!cards.TryGetValue(t.Id, out c)) { c = MakeCard(t); cards[t.Id] = c; list.Children.Insert(Math.Min(index, list.Children.Count), c.Card); }
                c.Name.Text = string.IsNullOrEmpty(t.Name) ? TaskIds.DisplayName(t.Id) : t.Name;
                SetSwitch(c.Switch, t.Enabled);
                c.Run.IsEnabled = t.Enabled && !t.Running;
                c.RunningPill.Visibility = t.Running ? Visibility.Visible : Visibility.Collapsed;

                string result = string.IsNullOrEmpty(t.LastResult) ? "Not run yet" : t.LastResult;
                if (t.LastRunMs.HasValue) result += "  ·  " + Fmt.Ago(Ctx.ToUtc(t.LastRunMs.Value), now);
                string full = string.IsNullOrEmpty(t.Detail) ? result : result + "\n" + t.Detail;
                if (c.Short != result || c.Full != full) { c.Short = result; c.Full = full; ShowResult(c); }
                Ui.Ref(c.Result, TextBlock.ForegroundProperty, t.LastOk == false ? "Bad" : "Muted");

                if (t.Running) { c.Due.Text = "running"; Ui.Ref(c.Due, TextBlock.ForegroundProperty, "AccentText"); }
                else if (!t.Enabled) { c.Due.Text = "off"; Ui.Ref(c.Due, TextBlock.ForegroundProperty, "Muted"); }
                else if (t.NextDueMs.HasValue) { c.Due.Text = Fmt.Until(Ctx.ToUtc(t.NextDueMs.Value), now); Ui.Ref(c.Due, TextBlock.ForegroundProperty, "Text"); }
                else { c.Due.Text = "next round"; Ui.Ref(c.Due, TextBlock.ForegroundProperty, "Muted"); }
                index++;
            }
            foreach (string id in cards.Keys.Where(k => !seen.Contains(k)).ToList())
            {
                TaskCard gone = cards[id];
                list.Children.Remove(gone.Card);
                form.Fields.RemoveAll(f => f.Group == gone);
                cards.Remove(id);
            }
            TaskCard eggs;
            if (cards.TryGetValue(TaskIds.Eggs, out eggs)) UpdatePets(eggs, pets, now);
        }

        /// <summary>The pet scan's line and its Scan pets now button on the Eggs card.</summary>
        void UpdatePets(TaskCard c, RemoteTask t, DateTime now)
        {
            if (c.ScanPets == null) return;
            if (t == null)
            {
                c.PetResult.Text = "The pet scan is not available.";
                c.ScanPets.IsEnabled = false;
                return;
            }
            string line = t.Running ? "Scanning your pets now." : string.IsNullOrEmpty(t.LastResult) ? "Pets not scanned yet." : "Last pet scan: " + t.LastResult;
            if (!t.Running && t.LastRunMs.HasValue) line += "  ·  " + Fmt.Ago(Ctx.ToUtc(t.LastRunMs.Value), now);
            if (!t.Running && t.Enabled && t.NextDueMs.HasValue) line += "  ·  next " + Fmt.Until(Ctx.ToUtc(t.NextDueMs.Value), now);
            if (!t.Enabled) line += "  ·  the pet scan is off";
            c.PetResult.Text = line;
            Ui.Ref(c.PetResult, TextBlock.ForegroundProperty, t.LastOk == false ? "Bad" : "Muted");
            c.ScanPets.IsEnabled = t.Enabled && !t.Running;
            c.ScanPets.Content = t.Running ? "Working..." : "Scan pets now";
            c.ScanPets.ToolTip = t.Enabled ? "Open every pet's info popup (free) and read it; nothing is changed" : "Tick 'Scan my pets' above and press Save first";
        }

        // ------------------------------------------------------------------ the task settings on the cards (0.5.1)

        /// <summary>Loads the cards' settings from the host when they changed (a card switch, the phone, another page), leaving the fields with unsaved edits alone.</summary>
        void LoadSettings(bool force)
        {
            if (!Ctx.HasHost || form.Fields.Count == 0) return;
            Settings s;
            try { s = Ctx.Host.GetSettings(); }
            catch (Exception ex) { Log.Warn("Reading settings for the task cards failed: " + ex.Message); return; }
            string signature = Json.Serialize(s.Automation);
            if (!force && signature == loadedSignature) return;
            loadedSignature = signature;
            // Every field not being edited is reloaded, on a card with unsaved edits too (0.6.12): the War clutch card shows the Mounts and Eggs cards'
            // war clutch settings as well, so a value saved on one card shows on the other at once. Edited fields keep what was typed.
            form.Load(s, f => !f.Touched);
        }

        void ShowUnsaved(TaskCard c)
        {
            bool unsaved = form.Fields.Any(f => f.Group == c && f.Touched);
            c.SaveBar.Visibility = unsaved ? Visibility.Visible : Visibility.Collapsed;
            c.Unsaved.Visibility = unsaved ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <summary>Saves the touched settings of the fields <paramref name="which"/> picks. False when one is not valid (its card is opened) or the host refused.</summary>
        bool SaveFields(Func<SettingsForm.Field, bool> which)
        {
            if (!Ctx.HasHost) return false;
            try
            {
                Settings s = Ctx.Host.GetSettings();
                var failed = new List<SettingsForm.Field>();
                List<string> errors = form.Apply(s, which, failed);
                if (errors.Count > 0)
                {
                    foreach (TaskCard c in failed.Select(f => f.Group).OfType<TaskCard>().Distinct()) SetOpen(c, true, false);
                    Ctx.SetStatus(errors[0], true);
                    MessageBox.Show(Ctx.Window, string.Join("\n", errors.Take(6)), "Settings not saved", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return false;
                }
                var r = Ctx.Host.SaveSettings(s);
                if (r == null || !r.Ok) { Ctx.SetStatus(r == null ? "Could not save the settings." : r.Message, true); return false; }
                Settings saved = Ctx.Host.GetSettings();
                form.Load(saved, f => f.Touched && which(f));
                loadedSignature = null;
                LoadSettings(true);
                foreach (TaskCard c in cards.Values) ShowUnsaved(c);
                Ctx.SetStatus(r.Message ?? "Settings saved.");
                return true;
            }
            catch (Exception ex)
            {
                Log.Error("Saving the task settings failed", ex);
                Ctx.SetStatus(ex.Message, true);
                return false;
            }
        }

        /// <summary>Restart and Exit save every card's edits.</summary>
        public override bool SavePending() { return !Dirty || SaveFields(f => true); }

        void RevertCard(TaskCard c)
        {
            if (!Ctx.HasHost) return;
            form.Load(Ctx.Host.GetSettings(), f => f.Group == c);
            ShowUnsaved(c);
            Ctx.SetStatus(c.Name.Text + ": settings reverted.");
        }

        void SetOpen(TaskCard c, bool open, bool remember)
        {
            c.Body.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            c.Arrow.RenderTransform = new RotateTransform(open ? 90 : 0);
            c.Chevron.ToolTip = open ? "Hide this task's settings" : "Show this task's settings";
            if (!remember || Ctx.Prefs == null || Ctx.IsDemo) return;
            Ctx.Prefs.OpenTaskCards = cards.Values.Where(x => x.Open).Select(x => x.Id).ToList();
            Ctx.Prefs.Save();
        }

        /// <summary>Opens one task's card (the Eggs card for the pet scan) and scrolls it into view. False when there is no such card.</summary>
        public bool OpenCard(string id)
        {
            TaskCard c;
            if (!cards.TryGetValue(CardOf(id), out c)) return false;
            SetOpen(c, true, true);
            c.Card.Dispatcher.BeginInvoke(new Action(() => c.Card.BringIntoView()), System.Windows.Threading.DispatcherPriority.Loaded);
            return true;
        }

        /// <summary>Opens or closes every card (the self-test; nothing is remembered).</summary>
        public void SetAllCards(bool open) { foreach (TaskCard c in cards.Values) SetOpen(c, open, false); }

        /// <summary>The settings under a card's row: the task's own options, its extra buttons, and Revert / Save for this card.</summary>
        void BuildBody(TaskCard c)
        {
            c.Body = new StackPanel { Margin = new Thickness(36, 12, 4, 2), Visibility = Visibility.Collapsed };
            form.Panel = c.Body;
            form.Group = c;
            bool any = false;
            form.Quietly(() => any = TaskSettings.Build(form, c.Id));
            var links = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
            Action<string, string> openTab = (label, tab) =>
            {
                var b = Ui.Button(label, () => Ctx.SelectTab(tab), "Ghost", "Show the " + tab + " tab");
                b.Margin = new Thickness(0, 0, 8, 0);
                links.Children.Add(b);
            };
            if (c.Id == TaskIds.Eggs)
            {
                c.PetResult = Ui.Text("", "Muted", false, 12, true);
                c.PetResult.Margin = new Thickness(0, 0, 0, 8);
                c.Body.Children.Add(c.PetResult);
                c.ScanPets = Ui.Button("Scan pets now", () => Ctx.Run(RemoteCommands.RunNow, UiContext.Args("task", TaskIds.Pets)), "Ghost", "Open every pet's info popup (free) and read it; nothing is changed");
                c.ScanPets.MinWidth = 110;
                c.ScanPets.Margin = new Thickness(0, 0, 8, 0);
                System.Windows.Automation.AutomationProperties.SetName(c.ScanPets, "Scan pets now");
                links.Children.Add(c.ScanPets);
                openTab("Open the Pets tab", "Pets");
            }
            else if (c.Id == TaskIds.Mounts) openTab("Open the Mounts tab", "Mounts");
            else if (c.Id == TaskIds.Research)
            {
                form.Note("Which tree to research, and how, is chosen on the Research tab.");
                openTab("Open the Research tab", "Research");
                any = true;
            }
            if (links.Children.Count > 0) c.Body.Children.Add(links);
            if (!any) form.Note("This task has no settings of its own.");

            var bar = new Grid { Margin = new Thickness(0, 2, 0, 4) };
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var note = Ui.Text("Unsaved changes on this card", "Warn", false, 12);
            note.VerticalAlignment = VerticalAlignment.Center;
            var revert = Ui.Button("Revert", () => RevertCard(c), "Ghost", "Put this card's settings back as they are saved");
            revert.Margin = new Thickness(0, 0, 8, 0);
            var save = Ui.Button("Save", () => SaveFields(f => f.Group == c), "Primary", "Save this card's settings");
            save.MinWidth = 80;
            System.Windows.Automation.AutomationProperties.SetName(save, "Save " + c.Id + " settings");
            Grid.SetColumn(revert, 1); Grid.SetColumn(save, 2);
            bar.Children.Add(note); bar.Children.Add(revert); bar.Children.Add(save);
            c.SaveBar = new Border { Child = bar, Visibility = Visibility.Collapsed };
            c.Body.Children.Add(c.SaveBar);

            if (Ctx.HasHost)
            {
                try { form.Load(Ctx.Host.GetSettings(), f => f.Group == c); }
                catch (Exception ex) { Log.Warn("Loading the " + c.Id + " settings failed: " + ex.Message); }
            }
        }

        // True while the page itself sets a switch from the engine state; those changes never send a command.
        bool syncingSwitch;

        void SetSwitch(CheckBox box, bool on)
        {
            bool was = syncingSwitch;
            syncingSwitch = true;
            try { box.IsChecked = on; }
            finally { syncingSwitch = was; }
        }

        TaskCard MakeCard(RemoteTask t)
        {
            var c = new TaskCard { Id = t.Id };
            c.Card = new Border { Padding = new Thickness(8, 10, 12, 10), Margin = new Thickness(0, 0, 0, 8), CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1) };
            Ui.Ref(c.Card, Border.BackgroundProperty, "Card");
            Ui.Ref(c.Card, Border.BorderBrushProperty, "Border");
            string title = string.IsNullOrEmpty(t.Name) ? TaskIds.DisplayName(t.Id) : t.Name;
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            c.Switch = new CheckBox { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0), ToolTip = "Include this task in rounds" };
            c.Switch.SetResourceReference(FrameworkElement.StyleProperty, "Switch");
            string id = t.Id;
            // Checked/Unchecked (not Click) so a mouse, the keyboard and UI Automation Toggle all send the command.
            RoutedEventHandler changed = (s, e) =>
            {
                if (syncingSwitch) return;
                SwitchCommands++;
                bool on = c.Switch.IsChecked == true;
                var r = Ctx.Run(RemoteCommands.SetTaskEnabled, UiContext.Args("task", id, "enabled", on));
                if (r != null && !r.Ok) SetSwitch(c.Switch, !on);
            };
            c.Switch.Checked += changed;
            c.Switch.Unchecked += changed;
            Grid.SetColumn(c.Switch, 1);

            // 0.5.1: the arrow (and the task's name) open the card to show its settings.
            c.Arrow = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M0,0 L5,4.5 L0,9"), StrokeThickness = 1.8, Width = 9, Height = 9, Stretch = Stretch.None,
                RenderTransformOrigin = new Point(0.3, 0.5), StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, Margin = new Thickness(3, 0, 0, 0)
            };
            c.Arrow.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "Muted");
            c.Chevron = new Button
            {
                Template = (ControlTemplate)System.Windows.Markup.XamlReader.Parse(ChevronTemplate), Content = c.Arrow, Width = 22, Height = 22,
                Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center, Cursor = System.Windows.Input.Cursors.Hand, Focusable = true
            };
            System.Windows.Automation.AutomationProperties.SetName(c.Chevron, title + " settings");
            System.Windows.Automation.AutomationProperties.SetHelpText(c.Chevron, "Shows or hides this task's settings");
            c.Chevron.Click += (s, e) => SetOpen(c, !c.Open, true);
            Grid.SetColumn(c.Chevron, 0);

            var text = new StackPanel { Margin = new Thickness(6, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
            var nameRow = new StackPanel { Orientation = Orientation.Horizontal };
            c.Name = Ui.Text("", null, true, 14);
            c.Name.Cursor = System.Windows.Input.Cursors.Hand;
            c.Name.ToolTip = "Click to show or hide this task's settings";
            c.Name.MouseLeftButtonUp += (s, e) => { SetOpen(c, !c.Open, true); e.Handled = true; };
            c.RunningPill = Ui.Pill("RUNNING", "AccentFg", "Accent", 10);
            c.RunningPill.Margin = new Thickness(8, 0, 0, 0);
            c.RunningPill.Visibility = Visibility.Collapsed;
            nameRow.Children.Add(c.Name);
            c.Info = MakeInfoButton(t.Id, title);
            nameRow.Children.Add(c.Info);
            nameRow.Children.Add(c.RunningPill);
            c.Unsaved = Ui.Text("unsaved changes", "Warn", false, 11.5);
            c.Unsaved.Margin = new Thickness(10, 0, 0, 0);
            c.Unsaved.VerticalAlignment = VerticalAlignment.Center;
            c.Unsaved.Visibility = Visibility.Collapsed;
            nameRow.Children.Add(c.Unsaved);
            c.Result = Ui.Text("", "Muted", false, 12);
            c.Result.Margin = new Thickness(0, 2, 0, 0);
            c.Result.Background = Brushes.Transparent;   // the whole line takes the click, not only its letters
            c.Result.MouseLeftButtonUp += (s, e) => { c.Expanded = !c.Expanded; ShowResult(c); e.Handled = true; };
            text.Children.Add(nameRow);
            text.Children.Add(c.Result);
            Grid.SetColumn(text, 2);

            c.Due = Ui.Text("", "Text", false, 12);
            c.Due.Margin = new Thickness(0, 0, 12, 0);
            c.Due.MinWidth = 70;
            c.Due.TextAlignment = TextAlignment.Right;
            Grid.SetColumn(c.Due, 3);

            c.Run = Ui.Button("Run now", () => Ctx.Run(RemoteCommands.RunNow, UiContext.Args("task", id)), "Small", "Queue this task now");
            c.Run.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(c.Run, 4);

            grid.Children.Add(c.Chevron); grid.Children.Add(c.Switch); grid.Children.Add(text); grid.Children.Add(c.Due); grid.Children.Add(c.Run);
            BuildBody(c);
            var outer = new StackPanel();
            outer.Children.Add(grid);
            outer.Children.Add(c.Body);
            c.Card.Child = outer;
            bool open = Ctx.Prefs != null && Ctx.Prefs.OpenTaskCards != null && Ctx.Prefs.OpenTaskCards.Contains(t.Id);
            SetOpen(c, open, false);
            return c;
        }

        // ------------------------------------------------------------------ side cards

        void UpdateInstance(RemoteStatus s)
        {
            Txt("InstanceName").Text = string.IsNullOrEmpty(s.InstanceName) ? "Not chosen yet" : s.InstanceName;
            var pill = Get<Border>("InstancePill");
            var state = Txt("InstanceState");
            string bg, fg, text;
            if (s.InstanceOpen == true) { text = "OPEN"; bg = "GoodBg"; fg = "Good"; }
            else if (s.InstanceOpen == false) { text = "CLOSED"; bg = "BtnBg"; fg = "Muted"; }
            else { text = "UNKNOWN"; bg = "BtnBg"; fg = "Muted"; }
            state.Text = text;
            Ui.Ref(pill, Border.BackgroundProperty, bg);
            Ui.Ref(state, TextBlock.ForegroundProperty, fg);
            Txt("InstanceDetail").Text = s.InstanceOpen == false ? "Closed between rounds, or by you." : s.InstanceOpen == true ? "The game window Anvil Aide controls." : "";
            Get<Button>("OpenInstance").IsEnabled = s.InstanceOpen != true;
            Get<Button>("CloseInstance").IsEnabled = s.InstanceOpen != false;
        }

        void UpdateNext(RemoteStatus s, DateTime now)
        {
            if (s.PausedUntilMs.HasValue && Ctx.ToUtc(s.PausedUntilMs.Value) > now)
            {
                Txt("NextRound").Text = "Paused";
                Txt("NextRoundDetail").Text = "You are playing. Resumes at " + Fmt.Clock(Ctx.ToUtc(s.PausedUntilMs.Value)) + " (" + Fmt.Duration(Ctx.ToUtc(s.PausedUntilMs.Value) - now) + " left).";
            }
            else if (!s.Running)
            {
                Txt("NextRound").Text = "Stopped";
                Txt("NextRoundDetail").Text = "Press Start to begin rounds.";
            }
            else if (s.NextRoundMs.HasValue)
            {
                DateTime next = Ctx.ToUtc(s.NextRoundMs.Value);
                Txt("NextRound").Text = Fmt.Until(next, now);
                Txt("NextRoundDetail").Text = "at " + Fmt.Clock(next) + " local time";
            }
            else
            {
                Txt("NextRound").Text = "Not scheduled";
                Txt("NextRoundDetail").Text = "";
            }
        }

        void UpdateKnowledge(DateTime now)
        {
            Knowledge k = Ctx.HasHost ? Ctx.Host.Knowledge : null;
            var research = k == null ? null : k.Research;
            var line = Txt("ResearchLine");
            if (research == null)
            {
                string summary = Ctx.Status == null || Ctx.Status.Research == null ? null : Ctx.Status.Research.Summary;
                line.Text = summary ?? "Not read yet";
                Txt("ResearchDetail").Text = "The first round reads the Tech Tree.";
            }
            else if (research.Active)
            {
                ResearchLineUp lineUp = research.LineUp != null && research.LineUp.DayStartUtc + EggPlan.Day > now ? research.LineUp : null;
                string tree = string.IsNullOrEmpty(research.Tree) ? "" : TreeIds.DisplayName(research.Tree) + " tree";
                line.Text = string.Join(" · ", new[] { tree, research.Node }.Where(x => !string.IsNullOrEmpty(x)));
                var parts = new List<string>();
                if (research.DoneUtc.HasValue) parts.Add("done " + Fmt.Until(research.DoneUtc.Value, now) + " (" + Fmt.Clock(research.DoneUtc.Value) + ")");
                if (!string.IsNullOrEmpty(research.Plan)) parts.Add("plan: " + research.Plan);
                if (lineUp != null) parts.Add(ResearchWarPlan.Describe(lineUp, now, ResearchWarPlan.LocalClock));
                Txt("ResearchDetail").Text = string.Join("\n", parts);
            }
            else if (research.HeldForUtc.HasValue && research.HeldForUtc.Value + ResearchWarPlan.StartMargin > now)
            {
                // a finished research kept for a war day that scores finished research (ResearchOptions.LineUpForWar)
                string tree = string.IsNullOrEmpty(research.Tree) ? "" : TreeIds.DisplayName(research.Tree) + " tree";
                line.Text = string.Join(" · ", new[] { tree, research.Node, "finished, kept for war day " + research.HeldDay }.Where(x => !string.IsNullOrEmpty(x)));
                Txt("ResearchDetail").Text = "claimed as war day " + research.HeldDay + " begins, " + Fmt.Until(research.HeldForUtc.Value, now) + " (" + Fmt.Clock(research.HeldForUtc.Value) + ")"
                    + (research.LineUp != null && research.LineUp.Started ? "\n" + ResearchWarPlan.Describe(research.LineUp, now, ResearchWarPlan.LocalClock) : "");
            }
            else
            {
                line.Text = "Idle: nothing is being researched";
                Txt("ResearchDetail").Text = string.IsNullOrEmpty(research.Plan) ? (research.Note ?? "") : "next: " + research.Plan;
            }

            // the info announcements of the game that were closed with Okay (newest first, the last three)
            AnnouncementLog notices = k == null ? null : k.Announcements;
            bool anyNotice = notices != null && notices.Recent != null && notices.Recent.Count > 0;
            Txt("AnnounceCap").Visibility = anyNotice ? Visibility.Visible : Visibility.Collapsed;
            Txt("AnnounceLine").Visibility = anyNotice ? Visibility.Visible : Visibility.Collapsed;
            Txt("AnnounceNote").Visibility = anyNotice ? Visibility.Visible : Visibility.Collapsed;
            if (anyNotice)
                Txt("AnnounceLine").Text = string.Join("\n", notices.Recent.AsEnumerable().Reverse().Take(3).Select(n => "\"" + n.Title + "\", " + Fmt.Ago(n.WhenUtc, now)));

            var eggs = k == null ? null : k.Eggs;
            if (eggs == null)
            {
                Txt("EggLeft").Text = "Not read yet";
                Txt("EggRight").Text = "";
                Txt("EggNote").Text = "";
            }
            else
            {
                Txt("EggLeft").Text = "Left: " + Slot(eggs.Left, now);
                Txt("EggRight").Text = "Right: " + Slot(eggs.Right, now);
                Txt("EggNote").Text = ((eggs.NoEggs ? "No eggs left to start. " : "") + (eggs.HatchedToday > 0 ? eggs.HatchedToday + " hatched today. " : "") + (eggs.Plan ?? "") + (string.IsNullOrEmpty(eggs.Reserve) ? "" : " " + eggs.Reserve)).Trim();
            }
        }

        static string Slot(EggSlotState e, DateTime now)
        {
            if (e == null) return "unknown";
            switch (e.State)
            {
                case "hatching": return "hatching" + (e.ReadyUtc.HasValue ? ", ready " + Fmt.Until(e.ReadyUtc.Value, now) : "");
                case "ready": return "ready to collect";
                case "empty": return "empty";
                case "locked": return "locked";
                default: return "unknown";
            }
        }

        // ------------------------------------------------------------------ screen thumbnail

        void MaybeFetchFrame(RemoteStatus s)
        {
            if (fetching || (DateTime.UtcNow - lastFrameFetch).TotalSeconds < 2 || !Ctx.HasHost) return;
            if (!Root.IsVisible) return;
            lastFrameFetch = DateTime.UtcNow;
            fetching = true;
            var host = Ctx.Host;
            Task.Run(() =>
            {
                try { return Ui.Png(host.GetLatestFramePng(), 560); }
                catch (Exception) { return null; }
            }).ContinueWith(t =>
            {
                fetching = false;
                if (t.IsFaulted || t.IsCanceled || t.Result == null) return;
                Ctx.Dispatcher.BeginInvoke(new Action(() =>
                {
                    Get<Image>("LatestFrame").Source = t.Result;
                    Txt("FrameHint").Visibility = Visibility.Collapsed;
                    frameMs = Ctx.Status != null && Ctx.Status.FrameMs.HasValue ? Ctx.Status.FrameMs.Value : 0;
                    UpdateFrameAge(Ctx.NowUtc);
                }));
            }, TaskScheduler.Default);
        }

        void UpdateFrameAge(DateTime now)
        {
            long ms = Ctx.Status != null && Ctx.Status.FrameMs.HasValue ? Ctx.Status.FrameMs.Value : frameMs;
            Txt("FrameAge").Text = ms == 0 ? "" : "captured " + Fmt.Ago(Ctx.ToUtc(ms), now);
        }
    }
}
