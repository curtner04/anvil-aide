using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using AnvilAide.Core;
using AnvilAide.Engine;
using AnvilAide.Remote;
using AnvilAide.Teach;

namespace AnvilAide.App
{
    /// <summary>
    /// Teach (0.6.0; the owner 2026-11-28: "Can we implement a 'teach me' concept like what is in Bastion Aide?"). Record a routine by playing it in BlueStacks,
    /// look at the drafted steps (switch steps off, drag them into order: any edit sends the routine back to draft), Rehearse (every live check against the
    /// recorded frames, nothing sent), Approve, and Run by hand: one routine, or all of them top to bottom in the order dragged here. "Teach this screen"
    /// picks the close button of a screen Anvil Aide saved as unknown. Every taught tap passes SafeInput's taught checks; pink gems are never spent.
    /// </summary>
    public sealed class TeachPage : PageBase
    {
        const string Xaml = """
<ScrollViewer xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" VerticalScrollBarVisibility="Auto" Padding="0,0,8,0">
 <StackPanel>
  <Border Style="{DynamicResource CardBorder}">
   <StackPanel>
    <TextBlock Text="RECORD A ROUTINE" Style="{DynamicResource Cap}"/>
    <TextBlock Style="{DynamicResource MutedText}" TextWrapping="Wrap" Margin="0,0,0,8" Text="Name it, press Record, then play the steps yourself in BlueStacks with the mouse. Anvil Aide only watches while it records: nothing is sent to the game, and no task runs until you press Stop. Long presses are never taught, and taps that could spend gems are left out."/>
    <Grid>
     <Grid.ColumnDefinitions><ColumnDefinition Width="*"/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions>
     <TextBox x:Name="RoutineName" Margin="0,0,8,0" VerticalContentAlignment="Center" ToolTip="The routine's name, for example Event tokens"/>
     <Button x:Name="RecordButton" Grid.Column="1" Content="Record" Style="{DynamicResource Primary}" MinWidth="110"/>
    </Grid>
    <TextBlock x:Name="RecordInfo" Style="{DynamicResource MutedText}" TextWrapping="Wrap" Margin="0,6,0,0"/>
   </StackPanel>
  </Border>
  <Border Style="{DynamicResource CardBorder}">
   <StackPanel>
    <Grid>
     <Grid.ColumnDefinitions><ColumnDefinition Width="*"/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions>
     <StackPanel>
      <TextBlock Text="ROUTINES" Style="{DynamicResource Cap}"/>
      <TextBlock Style="{DynamicResource MutedText}" TextWrapping="Wrap" Margin="0,0,0,6" Text="Drag to set the order. Run all runs every approved routine from the top down. Nothing taught runs on a schedule."/>
     </StackPanel>
     <Button x:Name="RunAll" Grid.Column="1" Content="Run all" Style="{DynamicResource Primary}" MinWidth="100" VerticalAlignment="Top" ToolTip="Run every approved routine, top to bottom"/>
    </Grid>
    <StackPanel x:Name="RoutineList"/>
    <TextBlock x:Name="NoRoutines" Style="{DynamicResource MutedText}" TextWrapping="Wrap" Text="No routines yet. Record one above."/>
   </StackPanel>
  </Border>
  <Border x:Name="RoutineCard" Style="{DynamicResource CardBorder}" Visibility="Collapsed">
   <StackPanel>
    <Grid>
     <Grid.ColumnDefinitions><ColumnDefinition Width="*"/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions>
     <StackPanel>
      <TextBlock Text="STEPS" Style="{DynamicResource Cap}"/>
      <TextBlock x:Name="RoutineTitle" Style="{DynamicResource H2}" TextWrapping="Wrap"/>
      <TextBlock x:Name="RoutineState" Style="{DynamicResource MutedText}" TextWrapping="Wrap" Margin="0,2,0,6"/>
     </StackPanel>
     <StackPanel Grid.Column="1" Orientation="Horizontal" VerticalAlignment="Top">
      <Button x:Name="Rehearse" Content="Rehearse" Style="{DynamicResource Ghost}" MinWidth="90" Margin="0,0,8,0" ToolTip="Check every step against its recorded screen; nothing is sent to the game"/>
      <Button x:Name="Approve" Content="Approve" Style="{DynamicResource Ghost}" MinWidth="90" Margin="0,0,8,0" ToolTip="Allow Run for a rehearsed routine"/>
      <Button x:Name="RunOne" Content="Run" Style="{DynamicResource Primary}" MinWidth="80" ToolTip="Run this approved routine now"/>
     </StackPanel>
    </Grid>
    <TextBlock Style="{DynamicResource MutedText}" TextWrapping="Wrap" FontSize="12" Margin="0,0,0,6" Text="Untick a step to leave it out; drag steps to reorder them. Any change sends the routine back to draft, so rehearse and approve it again."/>
    <StackPanel x:Name="StepList"/>
    <TextBlock x:Name="LeftOut" Style="{DynamicResource MutedText}" TextWrapping="Wrap" FontSize="12" Margin="0,8,0,0"/>
    <Image x:Name="StepImage" Height="300" HorizontalAlignment="Left" Margin="0,8,0,0" Stretch="Uniform"/>
    <Grid Margin="0,10,0,0">
     <Grid.ColumnDefinitions><ColumnDefinition Width="*"/><ColumnDefinition Width="Auto"/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions>
     <TextBox x:Name="RenameBox" Margin="0,0,8,0" VerticalContentAlignment="Center"/>
     <Button x:Name="Rename" Grid.Column="1" Content="Rename" Style="{DynamicResource Ghost}" MinWidth="80" Margin="0,0,8,0"/>
     <Button x:Name="DeleteRoutine" Grid.Column="2" Content="Delete" Style="{DynamicResource Danger}" MinWidth="80" ToolTip="Moves the routine to data\taught\_deleted"/>
    </Grid>
   </StackPanel>
  </Border>
  <Border Style="{DynamicResource CardBorder}">
   <StackPanel>
    <TextBlock Text="TAUGHT SCREENS" Style="{DynamicResource Cap}"/>
    <TextBlock Style="{DynamicResource MutedText}" TextWrapping="Wrap" Margin="0,0,0,6" Text="A popup Anvil Aide does not know stops its tasks. Teach it here: choose a saved picture of it, click its close button, and name it. Only that one button is ever tapped on it, and only when the screen looks exactly like this."/>
    <StackPanel x:Name="ScreenList"/>
    <Grid Margin="0,8,0,0">
     <Grid.ColumnDefinitions><ColumnDefinition Width="*"/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions>
     <ComboBox x:Name="FramePicker" Margin="0,0,8,0" ToolTip="Screens Anvil Aide saved as unknown (newest first)"/>
     <Button x:Name="RefreshFrames" Grid.Column="1" Content="Refresh" Style="{DynamicResource Ghost}" MinWidth="80"/>
    </Grid>
    <Grid x:Name="PickHost" HorizontalAlignment="Left" Margin="0,8,0,0" Cursor="Cross">
     <Image x:Name="PickImage" Height="420" Stretch="Uniform"/>
     <Canvas x:Name="PickMarks" IsHitTestVisible="False"/>
    </Grid>
    <TextBlock x:Name="PickInfo" Style="{DynamicResource MutedText}" TextWrapping="Wrap" Margin="0,6,0,0"/>
    <Grid Margin="0,6,0,0">
     <Grid.ColumnDefinitions><ColumnDefinition Width="*"/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions>
     <TextBox x:Name="ScreenName" Margin="0,0,8,0" VerticalContentAlignment="Center" ToolTip="A name for this screen, for example Event popup"/>
     <Button x:Name="TeachScreenButton" Grid.Column="1" Content="Teach this screen" Style="{DynamicResource Primary}" MinWidth="130"/>
    </Grid>
   </StackPanel>
  </Border>
 </StackPanel>
</ScrollViewer>
""";

        public const int FrameWidth = 1080, FrameHeight = 1920;
        const string DragFormat = "AnvilAide.Teach.Row";

        readonly TeachStore store;
        string selected;
        string routinesSig, stepsSig, screensSig;
        int selectedStep = -1;
        bool busy;
        string pickPath;
        int pickX = -1, pickY = -1;
        Point dragStart;
        string dragKind;
        int dragIndex = -1;
        List<string> frames = new List<string>();

        public TeachPage(UiContext ctx) : base(ctx)
        {
            Root = Ui.Load(Xaml);
            store = new TeachStore();
            Get<Button>("RecordButton").Click += (s, e) => RecordOrStop();
            Get<Button>("RunAll").Click += (s, e) => RunAll();
            Get<Button>("RunOne").Click += (s, e) => { if (selected != null) OffThread("Starting...", () => Ctx.Host.RunTaught(new List<string> { selected })); };
            Get<Button>("Rehearse").Click += (s, e) => { if (selected != null) OffThread("Rehearsing...", () => Ctx.Host.RehearseTaught(selected)); };
            Get<Button>("Approve").Click += (s, e) => { if (selected != null) OffThread("Approving...", () => Ctx.Host.ApproveTaught(selected)); };
            Get<Button>("Rename").Click += (s, e) => RenameSelected();
            Get<Button>("DeleteRoutine").Click += (s, e) => DeleteSelected();
            Get<Button>("RefreshFrames").Click += (s, e) => LoadFrames();
            Get<ComboBox>("FramePicker").SelectionChanged += (s, e) => ShowPick();
            Get<Image>("PickImage").MouseLeftButtonDown += PickClicked;
            Get<Button>("TeachScreenButton").Click += (s, e) => TeachScreenNow();
        }

        public override string Title { get { return "Teach"; } }
        public override string[] RequiredNames
        {
            get
            {
                return new[] { "RoutineName", "RecordButton", "RecordInfo", "RunAll", "RoutineList", "NoRoutines", "RoutineCard", "RoutineTitle", "RoutineState", "Rehearse",
                    "Approve", "RunOne", "StepList", "LeftOut", "StepImage", "RenameBox", "Rename", "DeleteRoutine", "ScreenList", "FramePicker", "RefreshFrames", "PickImage",
                    "PickMarks", "PickInfo", "ScreenName", "TeachScreenButton" };
            }
        }

        public override void Shown()
        {
            if (frames.Count == 0) LoadFrames();
            base.Shown();
        }

        // ------------------------------------------------------------------ reload

        public override void Reload()
        {
            if (!Ctx.HasHost) return;
            TeachStatus st;
            try { st = Ctx.Host.GetTeachStatus() ?? new TeachStatus(); }
            catch (Exception ex) { st = new TeachStatus { Message = ex.Message }; }
            ShowRecording(st);

            List<TaughtRoutine> routines;
            List<TaughtScreen> screens;
            try { routines = store.Routines(); screens = store.Screens(); }
            catch (Exception ex) { Ctx.SetStatus("The taught routines could not be read: " + ex.Message, true); return; }

            if (selected != null && !routines.Any(r => r.Slug == selected)) selected = null;
            string sig = string.Join("|", routines.Select(r => r.Slug + ":" + r.Name + ":" + r.Status + ":" + r.EnabledSteps + "/" + r.Steps.Count + ":" + r.LastResult + ":" + r.LastRun)) + "#" + selected + "#" + st.Running + "#" + busy;
            if (sig != routinesSig) { routinesSig = sig; ShowRoutines(routines, st); }

            TaughtRoutine sel = routines.FirstOrDefault(r => r.Slug == selected);
            string ssig = sel == null ? "-" : sel.Slug + ":" + sel.Status + ":" + sel.Checked + ":" + sel.LastResult + ":" + string.Join(",", sel.Steps.Select(x => x.Frame + (x.Enabled ? "+" : "-"))) + "#" + selectedStep + "#" + st.Running + "#" + busy;
            if (ssig != stepsSig) { stepsSig = ssig; ShowRoutine(sel, st); }

            string scsig = string.Join("|", screens.Select(x => x.Slug + ":" + x.Closed + ":" + x.LastClosed)) + "#" + busy;
            if (scsig != screensSig) { screensSig = scsig; ShowScreens(screens); }
            Get<Button>("TeachScreenButton").IsEnabled = !busy && pickPath != null && pickX >= 0 && !Ctx.IsDemo;
        }

        void ShowRecording(TeachStatus st)
        {
            var record = Get<Button>("RecordButton");
            record.Content = st.Recording ? "Stop" : "Record";
            record.SetResourceReference(FrameworkElement.StyleProperty, st.Recording ? "Danger" : "Primary");
            record.IsEnabled = !busy && !st.Running;
            Get<TextBox>("RoutineName").IsEnabled = !st.Recording && !busy;
            string info = st.Recording
                ? "Recording '" + st.RecordingName + "': " + st.Touches + " touch" + (st.Touches == 1 ? "" : "es") + " so far." + (string.IsNullOrEmpty(st.Problem) ? "" : " " + st.Problem)
                : (st.Message ?? "");
            if (st.Running) info = "A taught routine is running" + (st.Queued != null && st.Queued.Count > 0 ? " (" + st.Queued.Count + " more queued)" : "") + ".";
            Txt("RecordInfo").Text = info;
        }

        static string StatusText(TaughtRoutine r)
        {
            switch (r.Status)
            {
                case TaughtRoutine.ApprovedStatus: return "approved";
                case TaughtRoutine.Rehearsed: return "rehearsed, needs approval";
                default: return "draft, needs a rehearsal";
            }
        }

        static string StatusKey(TaughtRoutine r) { return r.Approved ? "Good" : r.Status == TaughtRoutine.Rehearsed ? "Warn" : "Muted"; }

        void ShowRoutines(List<TaughtRoutine> routines, TeachStatus st)
        {
            var list = Get<StackPanel>("RoutineList");
            list.Children.Clear();
            Get<TextBlock>("NoRoutines").Visibility = routines.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            for (int i = 0; i < routines.Count; i++)
            {
                TaughtRoutine r = routines[i];
                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var handle = Ui.Text("≡", "Muted", false, 16);
                handle.Margin = new Thickness(0, 0, 10, 0);
                handle.ToolTip = "Drag to reorder";
                grid.Children.Add(handle);
                var text = new StackPanel();
                text.Children.Add(Ui.Text((i + 1) + ". " + r.Name, "Text", true));
                string detail = r.EnabledSteps + " of " + r.Steps.Count + " step" + (r.Steps.Count == 1 ? "" : "s")
                    + (string.IsNullOrEmpty(r.LastRun) ? "" : "  ·  last run " + Short(r.LastRun) + (string.IsNullOrEmpty(r.LastResult) ? "" : ": " + r.LastResult));
                var d = Ui.Text(detail, "Muted", false, 12);
                d.TextTrimming = TextTrimming.CharacterEllipsis;
                text.Children.Add(d);
                Grid.SetColumn(text, 1);
                grid.Children.Add(text);
                var pill = Ui.Pill(StatusText(r), StatusKey(r), "Input");
                pill.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(pill, 2);
                grid.Children.Add(pill);
                Border row = Row(grid, r.Slug == selected);
                string slug = r.Slug;
                row.MouseLeftButtonUp += (s, e) => { if (dragKind == null) { selected = slug; selectedStep = -1; stepsSig = null; routinesSig = null; Reload(); } };
                Draggable(row, "routine", i);
                list.Children.Add(row);
            }
            Get<Button>("RunAll").IsEnabled = !busy && !st.Running && !st.Recording && routines.Any(r => r.Approved) && !Ctx.IsDemo;
        }

        Border Row(UIElement content, bool isSelected)
        {
            var b = new Border { Child = content, Padding = new Thickness(8, 6, 8, 6), Margin = new Thickness(0, 0, 0, 4), CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), Cursor = Cursors.Hand };
            Ui.Ref(b, Border.BorderBrushProperty, "Border");
            Ui.Ref(b, Border.BackgroundProperty, isSelected ? "Selected" : "Card");
            return b;
        }

        void ShowRoutine(TaughtRoutine r, TeachStatus st)
        {
            var card = Get<Border>("RoutineCard");
            card.Visibility = r == null ? Visibility.Collapsed : Visibility.Visible;
            if (r == null) return;
            Txt("RoutineTitle").Text = r.Name;
            var state = new List<string> { "Status: " + StatusText(r) };
            if (!string.IsNullOrEmpty(r.Checked)) state.Add("checked " + Short(r.Checked));
            if (!string.IsNullOrEmpty(r.LastResult)) state.Add(r.LastResult);
            Txt("RoutineState").Text = string.Join("  ·  ", state);
            if (Get<TextBox>("RenameBox").Tag as string != r.Slug) { Get<TextBox>("RenameBox").Text = r.Name; Get<TextBox>("RenameBox").Tag = r.Slug; }

            bool idle = !busy && !st.Running && !st.Recording && !Ctx.IsDemo;
            Get<Button>("Rehearse").IsEnabled = idle && r.EnabledSteps > 0;
            Get<Button>("Approve").IsEnabled = idle && r.Status == TaughtRoutine.Rehearsed;
            Get<Button>("RunOne").IsEnabled = idle && r.Approved && r.EnabledSteps > 0;
            Get<Button>("Rename").IsEnabled = !busy && !st.Running;
            Get<Button>("DeleteRoutine").IsEnabled = !busy && !st.Running;

            var list = Get<StackPanel>("StepList");
            list.Children.Clear();
            for (int i = 0; i < r.Steps.Count; i++)
            {
                TaughtStep step = r.Steps[i];
                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                var handle = Ui.Text("≡", "Muted", false, 16);
                handle.Margin = new Thickness(0, 0, 8, 0);
                handle.ToolTip = "Drag to reorder";
                grid.Children.Add(handle);
                var check = new CheckBox { IsChecked = step.Enabled, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0), IsEnabled = !st.Running, ToolTip = "Run this step" };
                int index = i;
                check.Click += (s, e) => SetStepEnabled(index, check.IsChecked == true);
                Grid.SetColumn(check, 1);
                grid.Children.Add(check);
                string what = (i + 1) + ". " + (string.IsNullOrEmpty(step.Summary) ? step.Kind + " at " + step.X + "," + step.Y : step.Summary);
                var t = Ui.Text(what, step.Enabled ? "Text" : "Muted", false, 0, true);
                Grid.SetColumn(t, 2);
                grid.Children.Add(t);
                Border row = Row(grid, i == selectedStep);
                row.MouseLeftButtonUp += (s, e) => { if (dragKind == null) { selectedStep = index; stepsSig = null; Reload(); } };
                Draggable(row, "step", i);
                list.Children.Add(row);
            }
            Txt("LeftOut").Text = r.Removed.Count == 0 ? "" : "Left out of the draft: " + string.Join("; ", r.Removed) + ".";

            var image = Get<Image>("StepImage");
            image.Source = null;
            if (selectedStep >= 0 && selectedStep < r.Steps.Count)
            {
                string file = store.FramePath(r.Slug, r.Steps[selectedStep].Frame);
                image.Source = LoadPng(file, 300);
            }
            image.Visibility = image.Source == null ? Visibility.Collapsed : Visibility.Visible;
        }

        void ShowScreens(List<TaughtScreen> screens)
        {
            var list = Get<StackPanel>("ScreenList");
            list.Children.Clear();
            if (screens.Count == 0) { list.Children.Add(Ui.Text("No taught screens yet.", "Muted", false, 0, true)); return; }
            foreach (TaughtScreen sc in screens)
            {
                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var text = new StackPanel();
                text.Children.Add(Ui.Text(sc.Name, "Text", true));
                text.Children.Add(Ui.Text("Close button at " + sc.CloseX + "," + sc.CloseY + "  ·  closed " + sc.Closed + " time" + (sc.Closed == 1 ? "" : "s")
                    + (string.IsNullOrEmpty(sc.LastClosed) ? "" : ", last " + Short(sc.LastClosed)), "Muted", false, 12));
                grid.Children.Add(text);
                string slug = sc.Slug;
                Button forget = Ui.Button("Forget", () => OffThread("Forgetting...", () => Ctx.Host.ForgetTaughtScreen(slug)), "Ghost", "Never tap this screen's close button again");
                forget.IsEnabled = !busy && !Ctx.IsDemo;
                forget.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(forget, 1);
                grid.Children.Add(forget);
                list.Children.Add(Row(grid, false));
            }
        }

        // ------------------------------------------------------------------ actions

        void RecordOrStop()
        {
            TeachStatus st = Ctx.Host.GetTeachStatus();
            if (st != null && st.Recording) { OffThread("Stopping and drafting...", () => Ctx.Host.StopTeachRecording(), r => { if (r.Ok) SelectNewest(); }); return; }
            string name = (Get<TextBox>("RoutineName").Text ?? "").Trim();
            if (name.Length == 0) { Ctx.SetStatus("Give the routine a name first.", true); return; }
            OffThread("Starting the recording...", () => Ctx.Host.StartTeachRecording(name), r => { if (r.Ok) Get<TextBox>("RoutineName").Text = ""; });
        }

        void SelectNewest()
        {
            try
            {
                TaughtRoutine newest = store.Routines().OrderByDescending(r => r.Created, StringComparer.Ordinal).FirstOrDefault();
                if (newest != null) { selected = newest.Slug; selectedStep = -1; }
            }
            catch (Exception) { }
        }

        void RunAll()
        {
            List<string> order;
            try { order = store.Routines().Where(r => r.Approved && r.EnabledSteps > 0).Select(r => r.Slug).ToList(); }
            catch (Exception ex) { Ctx.SetStatus(ex.Message, true); return; }
            if (order.Count == 0) { Ctx.SetStatus("No routine is approved yet.", true); return; }
            OffThread("Starting " + order.Count + " routine(s)...", () => Ctx.Host.RunTaught(order));
        }

        void OffThread(string working, Func<CommandResult> work, Action<CommandResult> after = null)
        {
            if (busy || !Ctx.HasHost) return;
            busy = true;
            Ctx.SetStatus(working);
            Reload();
            Task.Run(() =>
            {
                try { return work(); }
                catch (Exception ex) { return CommandResult.Fail(ex.Message); }
            }).ContinueWith(t =>
            {
                CommandResult r = t.Result ?? CommandResult.Fail("No answer from the engine.");
                Ctx.Dispatcher.BeginInvoke(new Action(() =>
                {
                    busy = false;
                    Ctx.SetStatus(r.Message ?? (r.Ok ? "Done." : "Not done."), !r.Ok);
                    if (after != null) after(r);
                    routinesSig = stepsSig = screensSig = null;
                    Reload();
                }));
            });
        }

        /// <summary>Loads, changes and saves the selected routine (un-approving it), then tells the engine.</summary>
        void EditSelected(Action<TaughtRoutine> edit, bool unapprove = true)
        {
            if (selected == null) return;
            try
            {
                TaughtRoutine r = store.Load(selected);
                if (r == null) return;
                bool wasApproved = r.Status != TaughtRoutine.Draft;
                edit(r);
                if (unapprove) r.Changed();
                store.Save(r);
                if (unapprove && wasApproved) Ctx.SetStatus("'" + r.Name + "' changed, so it is a draft again. Rehearse and approve it before it runs.");
                Ctx.Host.TeachChanged();
            }
            catch (Exception ex) { Ctx.SetStatus("The routine could not be saved: " + ex.Message, true); }
            stepsSig = routinesSig = null;
            Reload();
        }

        void SetStepEnabled(int index, bool on)
        {
            EditSelected(r => { if (index >= 0 && index < r.Steps.Count) r.Steps[index].Enabled = on; });
        }

        void RenameSelected()
        {
            string name = (Get<TextBox>("RenameBox").Text ?? "").Trim();
            if (name.Length == 0) { Ctx.SetStatus("Type a name first.", true); return; }
            EditSelected(r => r.Name = name, false);
        }

        void DeleteSelected()
        {
            if (selected == null) return;
            TaughtRoutine r = store.Load(selected);
            if (r == null) return;
            if (MessageBox.Show(Ctx.Window, "Delete the routine '" + r.Name + "'? It is moved to data\\taught\\_deleted.", "Delete routine", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
            try { store.Delete(selected); Ctx.Host.TeachChanged(); Ctx.SetStatus("Deleted '" + r.Name + "'."); }
            catch (Exception ex) { Ctx.SetStatus("The routine could not be deleted: " + ex.Message, true); }
            selected = null;
            routinesSig = stepsSig = null;
            Reload();
        }

        /// <summary>Moves a routine in the run order (drag), saved to order.json. Changes no routine.</summary>
        public void MoveRoutine(int from, int to)
        {
            List<string> order = store.Routines().Select(r => r.Slug).ToList();
            if (!Move(order, from, to)) return;
            try { store.SaveOrder(order); Ctx.Host.TeachChanged(); }
            catch (Exception ex) { Ctx.SetStatus("The order could not be saved: " + ex.Message, true); }
            routinesSig = null;
            Reload();
        }

        /// <summary>Moves a step (drag). The routine goes back to draft.</summary>
        public void MoveStep(int from, int to)
        {
            EditSelected(r => { if (Move(r.Steps, from, to)) { if (selectedStep == from) selectedStep = to; } });
        }

        static bool Move<T>(List<T> list, int from, int to)
        {
            if (from < 0 || from >= list.Count || to < 0 || to >= list.Count || from == to) return false;
            T item = list[from];
            list.RemoveAt(from);
            list.Insert(to, item);
            return true;
        }

        // ------------------------------------------------------------------ drag to reorder

        void Draggable(Border row, string kind, int index)
        {
            row.AllowDrop = true;
            row.PreviewMouseLeftButtonDown += (s, e) => { dragStart = e.GetPosition(null); dragIndex = index; };
            row.MouseMove += (s, e) =>
            {
                if (e.LeftButton != MouseButtonState.Pressed || dragIndex != index || dragKind != null) return;
                Vector moved = e.GetPosition(null) - dragStart;
                if (Math.Abs(moved.Y) < SystemParameters.MinimumVerticalDragDistance && Math.Abs(moved.X) < SystemParameters.MinimumHorizontalDragDistance) return;
                if (e.OriginalSource is CheckBox) return;
                dragKind = kind;
                try { DragDrop.DoDragDrop(row, new DataObject(DragFormat, kind + ":" + index), DragDropEffects.Move); }
                finally { dragKind = null; dragIndex = -1; }
            };
            row.DragOver += (s, e) =>
            {
                string data = e.Data.GetData(DragFormat) as string;
                e.Effects = data != null && data.StartsWith(kind + ":", StringComparison.Ordinal) ? DragDropEffects.Move : DragDropEffects.None;
                e.Handled = true;
            };
            row.DragEnter += (s, e) => Ui.Ref(row, Border.BorderBrushProperty, "Accent");
            row.DragLeave += (s, e) => Ui.Ref(row, Border.BorderBrushProperty, "Border");
            row.Drop += (s, e) =>
            {
                Ui.Ref(row, Border.BorderBrushProperty, "Border");
                string data = e.Data.GetData(DragFormat) as string;
                int from;
                if (data == null || !data.StartsWith(kind + ":", StringComparison.Ordinal) || !int.TryParse(data.Substring(kind.Length + 1), out from)) return;
                e.Handled = true;
                int to = index;
                Ctx.Dispatcher.BeginInvoke(new Action(() => { if (kind == "routine") MoveRoutine(from, to); else MoveStep(from, to); }));
            };
        }

        // ------------------------------------------------------------------ teach a screen

        void LoadFrames()
        {
            try { frames = ScreenTeacher.UnknownFrames(Paths.Diagnostics, 40); }
            catch (Exception) { frames = new List<string>(); }
            var picker = Get<ComboBox>("FramePicker");
            picker.Items.Clear();
            foreach (string f in frames) picker.Items.Add(System.IO.Path.GetFileName(f));
            if (frames.Count == 0) Txt("PickInfo").Text = "No unknown screens are saved yet. When a task stops on a screen Anvil Aide does not know, its picture appears here.";
            else picker.SelectedIndex = 0;
        }

        /// <summary>The banner's "Teach this screen": reloads the saved unknown screens and shows the newest one.</summary>
        public void PickNewestUnknown()
        {
            LoadFrames();
            if (frames.Count > 0) { Get<ComboBox>("FramePicker").SelectedIndex = 0; ShowPick(); }
            Get<Image>("PickImage").BringIntoView();
        }

        void ShowPick()
        {
            int i = Get<ComboBox>("FramePicker").SelectedIndex;
            pickPath = i >= 0 && i < frames.Count ? frames[i] : null;
            pickX = pickY = -1;
            Get<Canvas>("PickMarks").Children.Clear();
            Get<Image>("PickImage").Source = pickPath == null ? null : LoadPng(pickPath, 420);
            Txt("PickInfo").Text = pickPath == null ? "" : "Click the screen's close button in the picture.";
            Reload();
        }

        void PickClicked(object sender, MouseButtonEventArgs e)
        {
            var image = Get<Image>("PickImage");
            if (pickPath == null || image.ActualWidth <= 0 || image.ActualHeight <= 0) return;
            Point p = e.GetPosition(image);
            pickX = (int)Math.Round(p.X * FrameWidth / image.ActualWidth);
            pickY = (int)Math.Round(p.Y * FrameHeight / image.ActualHeight);
            var marks = Get<Canvas>("PickMarks");
            marks.Children.Clear();
            var dot = new Ellipse { Width = 18, Height = 18, StrokeThickness = 3 };
            Ui.Ref(dot, Shape.StrokeProperty, "Accent");
            Canvas.SetLeft(dot, p.X - 9);
            Canvas.SetTop(dot, p.Y - 9);
            marks.Children.Add(dot);
            Txt("PickInfo").Text = "Close button at " + pickX + "," + pickY + ". Name the screen and press Teach this screen.";
            Reload();
        }

        void TeachScreenNow()
        {
            string name = (Get<TextBox>("ScreenName").Text ?? "").Trim();
            if (pickPath == null || pickX < 0) { Ctx.SetStatus("Choose a picture and click its close button first.", true); return; }
            if (name.Length == 0) { Ctx.SetStatus("Give the screen a name first.", true); return; }
            string path = pickPath;
            int x = pickX, y = pickY;
            OffThread("Checking the screen...", () => Ctx.Host.TeachScreen(path, x, y, name), r =>
            {
                Txt("PickInfo").Text = r.Message ?? "";
                if (r.Ok) { Get<TextBox>("ScreenName").Text = ""; pickX = pickY = -1; Get<Canvas>("PickMarks").Children.Clear(); }
            });
        }

        // ------------------------------------------------------------------ helpers

        static System.Windows.Media.Imaging.BitmapSource LoadPng(string path, int height)
        {
            try { return path != null && File.Exists(path) ? Ui.Png(File.ReadAllBytes(path), height) : null; }
            catch (Exception) { return null; }
        }

        static string Short(string iso)
        {
            DateTime d;
            if (DateTime.TryParse(iso, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out d))
                return d.ToLocalTime().ToString("MMM d HH:mm", System.Globalization.CultureInfo.InvariantCulture);
            return iso;
        }
    }
}
