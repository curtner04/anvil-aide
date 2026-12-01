using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using AnvilAide.Core;
using AnvilAide.Tasks;
using AnvilAide.Tree;

namespace AnvilAide.App
{
    /// <summary>Ordered research goals (tree, mode, focus node), the research status and the learned tree maps.</summary>
    public sealed class ResearchPage : PageBase
    {
        const string Xaml = """
<ScrollViewer xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" VerticalScrollBarVisibility="Auto" Padding="0,0,8,0">
 <StackPanel>
  <Border Style="{DynamicResource CardBorder}">
   <StackPanel>
    <Grid>
     <Grid.ColumnDefinitions><ColumnDefinition Width="*"/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions>
     <TextBlock Text="RESEARCH GOALS" Style="{DynamicResource Cap}"/>
     <CheckBox x:Name="ResearchEnabled" Grid.Column="1" Style="{DynamicResource Switch}" Content="Keep research running" ToolTip="Claim finished research and start the next one whenever the research slot is idle"/>
    </Grid>
    <TextBlock Style="{DynamicResource MutedText}" Margin="0,0,0,10" Text="Goals are tried from the top: the first goal that has something to start wins. A Focus node that is maxed (or locked) falls through to the next goal. Level sweep brings every node to 1/5 before any reaches 2/5, and so on. First available upgrades the first node, top to bottom, that can still be upgraded."/>
    <StackPanel x:Name="GoalList"/>
    <TextBlock x:Name="GoalHint" Style="{DynamicResource MutedText}" FontSize="12" Margin="0,6,0,0" Visibility="Collapsed"/>
    <Grid Margin="0,12,0,0">
     <Grid.ColumnDefinitions><ColumnDefinition Width="Auto"/><ColumnDefinition Width="*"/><ColumnDefinition Width="Auto"/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions>
     <Button x:Name="AddGoal" Content="+ Add goal"/>
     <TextBlock x:Name="GoalDirty" Grid.Column="1" Margin="12,0,0,0" VerticalAlignment="Center" Foreground="{DynamicResource Warn}" FontSize="12"/>
     <Button x:Name="RevertGoals" Grid.Column="2" Content="Revert" Style="{DynamicResource Ghost}" Margin="0,0,8,0"/>
     <Button x:Name="SaveGoals" Grid.Column="3" Content="Save goals" Style="{DynamicResource Primary}" MinWidth="100"/>
    </Grid>
   </StackPanel>
  </Border>

  <Border Style="{DynamicResource CardBorder}">
   <StackPanel>
    <TextBlock Text="STATUS" Style="{DynamicResource Cap}"/>
    <TextBlock x:Name="ResearchState" Style="{DynamicResource H2}" TextWrapping="Wrap"/>
    <TextBlock x:Name="ResearchPlan" Style="{DynamicResource MutedText}" Margin="0,2,0,0"/>
    <TextBlock x:Name="ResearchNote" Style="{DynamicResource MutedText}" FontSize="12" Margin="0,2,0,0"/>
    <WrapPanel x:Name="TreeChips" Margin="0,10,0,0"/>
   </StackPanel>
  </Border>

  <Border Style="{DynamicResource CardBorder}">
   <StackPanel>
    <Grid>
     <Grid.ColumnDefinitions><ColumnDefinition Width="*"/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions>
     <TextBlock Text="TREE MAP" Style="{DynamicResource Cap}"/>
     <ComboBox x:Name="MapTree" Grid.Column="1" MinWidth="190"/>
    </Grid>
    <TextBlock x:Name="MapInfo" Style="{DynamicResource MutedText}" FontSize="12" Margin="0,0,0,8"/>
    <StackPanel x:Name="MapHost"/>
   </StackPanel>
  </Border>
 </StackPanel>
</ScrollViewer>
""";

        List<ResearchGoal> draft = new List<ResearchGoal>();
        bool draftEnabled = true;
        bool dirty;
        bool loading;
        string loadedSignature, goalMapSignature;
        Table mapTable;
        string mapTree = TreeIds.Forge;
        string mapSignature;

        public ResearchPage(UiContext ctx) : base(ctx)
        {
            Root = Ui.Load(Xaml);
            var combo = Get<ComboBox>("MapTree");
            foreach (string id in TreeIds.All) combo.Items.Add(new ComboBoxItem { Content = TreeIds.DisplayName(id) + " tree", Tag = id });
            combo.SelectedIndex = 0;
            combo.SelectionChanged += (s, e) =>
            {
                var item = combo.SelectedItem as ComboBoxItem;
                if (item != null) { mapTree = (string)item.Tag; mapSignature = null; ReloadMap(); }
            };
            mapTable = new Table(new TableCol("Node"), new TableCol("Order", 60), new TableCol("Level", 80), new TableCol("State", 130));
            Get<StackPanel>("MapHost").Children.Add(mapTable.Panel);

            Get<Button>("AddGoal").Click += (s, e) =>
            {
                if (draft.Count >= 12) return;
                draft.Add(new ResearchGoal { Tree = TreeIds.Forge, Mode = ResearchModes.First });
                MarkDirty(); RebuildGoals();
            };
            Get<Button>("RevertGoals").Click += (s, e) => { dirty = false; loadedSignature = null; Reload(); Ctx.SetStatus("Research goals reverted."); };
            Get<Button>("SaveGoals").Click += (s, e) => SavePending();
            RoutedEventHandler researchChanged = (s, e) => { if (!loading) { draftEnabled = Get<CheckBox>("ResearchEnabled").IsChecked == true; MarkDirty(); } };
            Get<CheckBox>("ResearchEnabled").Checked += researchChanged;
            Get<CheckBox>("ResearchEnabled").Unchecked += researchChanged;
        }

        public override string Title { get { return "Research"; } }
        public override string[] RequiredNames { get { return new[] { "ResearchEnabled", "GoalList", "AddGoal", "SaveGoals", "RevertGoals", "ResearchState", "ResearchPlan", "TreeChips", "MapTree", "MapHost" }; } }
        public override bool ReloadOnTimer { get { return !dirty; } }
        public override bool Dirty { get { return dirty; } }

        void MarkDirty()
        {
            dirty = true;
            Txt("GoalDirty").Text = "Unsaved changes";
        }

        public override bool SavePending()
        {
            if (!dirty) return true;
            if (!Ctx.HasHost) return false;
            try
            {
                Settings s = Ctx.Host.GetSettings();
                s.Automation.Research.Enabled = draftEnabled;
                s.Automation.Research.Goals = draft.Select(g => new ResearchGoal { Tree = g.Tree, Mode = g.Mode, FocusNode = g.Mode == ResearchModes.Focus ? g.FocusNode : null }).ToList();
                var r = Ctx.Host.SaveSettings(s);
                if (r == null || !r.Ok) { Ctx.SetStatus(r == null ? "Could not save the research goals." : r.Message, true); return false; }
                dirty = false;
                Txt("GoalDirty").Text = "";
                loadedSignature = null;
                bool noNode = s.Automation.Research.Goals.Any(g => g.Mode == ResearchModes.Focus && string.IsNullOrEmpty(g.FocusNode));
                Ctx.SetStatus(noNode ? "Research goals saved. A Focus goal with no node chosen is skipped until you pick one." : "Research goals saved.");
                Reload();
                return true;
            }
            catch (Exception ex)
            {
                Log.Error("Saving research goals failed", ex);
                Ctx.SetStatus(ex.Message, true);
                return false;
            }
        }

        public override void Reload()
        {
            if (!Ctx.HasHost) return;
            Settings current = dirty ? null : Ctx.Host.GetSettings();
            string signature = current == null ? null : Json.Serialize(current.Automation.Research);
            if (!dirty && signature != loadedSignature)
            {
                Settings s = current;
                loadedSignature = signature;
                draftEnabled = s.Automation.Research.Enabled;
                draft = s.Automation.Research.Goals.Select(g => new ResearchGoal { Tree = g.Tree, Mode = g.Mode, FocusNode = g.FocusNode }).ToList();
                loading = true;
                try { Get<CheckBox>("ResearchEnabled").IsChecked = draftEnabled; }
                finally { loading = false; }
                Txt("GoalDirty").Text = "";
                RebuildGoals();
            }
            // A tree that was surveyed meanwhile fills its node picker.
            string maps = string.Join(";", TreeIds.All.Select(id =>
            {
                TreeMap m = Ctx.Host.Knowledge.GetTreeMap(id);
                return m == null ? "-" : m.SurveyedUtc.Ticks + ":" + m.Nodes.Count + ":" + m.Nodes.Count(n => !string.IsNullOrEmpty(n.Name));
            }));
            if (maps != goalMapSignature)
            {
                bool first = goalMapSignature == null;
                goalMapSignature = maps;
                if (!first) RebuildGoals();
            }
            UpdateStatus();
            ReloadMap();
        }

        public override void Tick() { UpdateStatus(); }

        // ------------------------------------------------------------------ goals

        static string ModeName(string mode)
        {
            return mode == ResearchModes.Focus ? "Focus one node" : mode == ResearchModes.Sweep ? "Level sweep" : "First available";
        }

        void RebuildGoals()
        {
            var list = Get<StackPanel>("GoalList");
            list.Children.Clear();
            bool needsSurvey = false;
            for (int i = 0; i < draft.Count; i++)
            {
                ResearchGoal goal = draft[i];
                int index = i;
                var grid = new Grid { Margin = new Thickness(0, 0, 0, 8) };
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(190) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 120 });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var badge = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(11), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
                Ui.Ref(badge, Border.BackgroundProperty, "BtnBg");
                badge.Child = Ui.Text((i + 1).ToString(), "Text", true, 12);
                ((TextBlock)badge.Child).HorizontalAlignment = HorizontalAlignment.Center;
                Grid.SetColumn(badge, 0);

                var tree = new ComboBox { Margin = new Thickness(0, 0, 8, 0) };
                foreach (string id in TreeIds.All) tree.Items.Add(new ComboBoxItem { Content = TreeIds.DisplayName(id), Tag = id });
                tree.SelectedIndex = Math.Max(0, Array.IndexOf(TreeIds.All, goal.Tree));
                tree.SelectionChanged += (s, e) =>
                {
                    var item = tree.SelectedItem as ComboBoxItem;
                    if (item == null || (string)item.Tag == goal.Tree) return;
                    goal.Tree = (string)item.Tag; goal.FocusNode = null; MarkDirty(); RebuildGoals();
                };
                Grid.SetColumn(tree, 1);

                var mode = new ComboBox { Margin = new Thickness(0, 0, 8, 0) };
                foreach (string m in ResearchModes.All) mode.Items.Add(new ComboBoxItem { Content = ModeName(m), Tag = m });
                mode.SelectedIndex = Math.Max(0, Array.IndexOf(ResearchModes.All, goal.Mode));
                mode.SelectionChanged += (s, e) =>
                {
                    var item = mode.SelectedItem as ComboBoxItem;
                    if (item == null || (string)item.Tag == goal.Mode) return;
                    goal.Mode = (string)item.Tag; if (goal.Mode != ResearchModes.Focus) goal.FocusNode = null; MarkDirty(); RebuildGoals();
                };
                Grid.SetColumn(mode, 2);

                FrameworkElement node;
                if (goal.Mode == ResearchModes.Focus)
                {
                    var combo = new ComboBox { Margin = new Thickness(0, 0, 8, 0) };
                    TreeMap map = Ctx.Host.Knowledge.GetTreeMap(goal.Tree);
                    List<TreeNode> nodes = map == null ? new List<TreeNode>() : map.InOrder();
                    if (nodes.Count == 0)
                    {
                        combo.Items.Add(new ComboBoxItem { Content = "Not surveyed yet", Tag = "" });
                        combo.SelectedIndex = 0;
                        combo.IsEnabled = false;
                        needsSurvey = true;
                    }
                    else
                    {
                        combo.Items.Add(new ComboBoxItem { Content = "Choose a node...", Tag = "" });
                        int selected = 0;
                        foreach (TreeNode n in nodes)
                        {
                            combo.Items.Add(new ComboBoxItem { Content = NodeLabel(n), Tag = n.Id });
                            if (n.Id == goal.FocusNode) selected = combo.Items.Count - 1;
                        }
                        if (!string.IsNullOrEmpty(goal.FocusNode) && selected == 0)
                        {
                            combo.Items.Add(new ComboBoxItem { Content = goal.FocusNode + " (not in the map)", Tag = goal.FocusNode });
                            selected = combo.Items.Count - 1;
                        }
                        combo.SelectedIndex = selected;
                        combo.SelectionChanged += (s, e) =>
                        {
                            var item = combo.SelectedItem as ComboBoxItem;
                            if (item == null) return;
                            string id = (string)item.Tag;
                            string value = id.Length == 0 ? null : id;
                            if (value == goal.FocusNode) return;
                            goal.FocusNode = value; MarkDirty();
                        };
                    }
                    node = combo;
                }
                else
                {
                    node = Ui.Text(goal.Mode == ResearchModes.Sweep ? "every node, lowest level first" : "first node that can be upgraded", "Muted", false, 12);
                    node.Margin = new Thickness(2, 0, 8, 0);
                }
                Grid.SetColumn(node, 3);

                var buttons = new StackPanel { Orientation = Orientation.Horizontal };
                var up = Ui.Button("▲", () => { if (index > 0) { var g = draft[index]; draft.RemoveAt(index); draft.Insert(index - 1, g); MarkDirty(); RebuildGoals(); } }, "Small", "Move up");
                var down = Ui.Button("▼", () => { if (index < draft.Count - 1) { var g = draft[index]; draft.RemoveAt(index); draft.Insert(index + 1, g); MarkDirty(); RebuildGoals(); } }, "Small", "Move down");
                var remove = Ui.Button("✕", () => { if (draft.Count > 1) { draft.RemoveAt(index); MarkDirty(); RebuildGoals(); } }, "Small", draft.Count > 1 ? "Remove this goal" : "At least one goal is needed");
                up.Margin = new Thickness(0, 0, 3, 0); down.Margin = new Thickness(0, 0, 3, 0);
                up.IsEnabled = index > 0; down.IsEnabled = index < draft.Count - 1; remove.IsEnabled = draft.Count > 1;
                buttons.Children.Add(up); buttons.Children.Add(down); buttons.Children.Add(remove);
                Grid.SetColumn(buttons, 4);

                grid.Children.Add(badge); grid.Children.Add(tree); grid.Children.Add(mode); grid.Children.Add(node); grid.Children.Add(buttons);
                list.Children.Add(grid);
            }
            var hint = Txt("GoalHint");
            hint.Visibility = needsSurvey ? Visibility.Visible : Visibility.Collapsed;
            hint.Text = "Focus goals list the tree's nodes once the tree has been surveyed. The first research run scrolls through the tree, reads every node and fills the picker; until then this goal waits.";
            Get<Button>("AddGoal").IsEnabled = draft.Count < 12;
        }

        static string NodeLabel(TreeNode n)
        {
            string name = TechTreeNames.Label(n);
            string level = n.Level < 0 ? "?" : n.Level.ToString();
            return name + "  (" + level + "/" + (n.Max > 0 ? n.Max.ToString() : "?") + ")" + (n.Maxed ? "  maxed" : n.Locked ? "  locked" : "");
        }

        // ------------------------------------------------------------------ status and map

        void UpdateStatus()
        {
            if (!Ctx.HasHost) return;
            ResearchStatus r = Ctx.Host.Knowledge.Research;
            DateTime now = Ctx.NowUtc;
            var state = Txt("ResearchState");
            var chips = Get<WrapPanel>("TreeChips");
            if (r == null)
            {
                state.Text = "Not read yet";
                Txt("ResearchPlan").Text = "The first round opens the Tech Tree and reads the four tree cards.";
                Txt("ResearchNote").Text = "";
                chips.Children.Clear();
                return;
            }
            if (r.Active)
            {
                string what = string.Join(" · ", new[] { string.IsNullOrEmpty(r.Tree) ? null : TreeIds.DisplayName(r.Tree) + " tree", r.Node }.Where(x => !string.IsNullOrEmpty(x)));
                state.Text = "Researching: " + (what.Length == 0 ? "a node" : what) + (r.DoneUtc.HasValue ? "  ·  done " + Fmt.Until(r.DoneUtc.Value, now) : "");
            }
            else state.Text = "Research slot is idle";
            Txt("ResearchPlan").Text = (string.IsNullOrEmpty(r.Plan) ? "" : "Next: " + r.Plan)
                + (r.LineUp != null && r.LineUp.DayStartUtc + EggPlan.Day > now ? (string.IsNullOrEmpty(r.Plan) ? "" : "\n") + ResearchWarPlan.Describe(r.LineUp, now, ResearchWarPlan.LocalClock) : "");
            Txt("ResearchNote").Text = (string.IsNullOrEmpty(r.Note) ? "" : r.Note + "  ") + "Read " + Fmt.Ago(r.ObservedUtc, now) + ".";

            string sig = string.Join(";", r.TreePercent.Select(kv => kv.Key + "=" + kv.Value));
            if ((string)chips.Tag != sig)
            {
                chips.Tag = sig;
                chips.Children.Clear();
                foreach (string id in TreeIds.All)
                {
                    double pct;
                    if (!r.TreePercent.TryGetValue(id, out pct)) continue;
                    var chip = Ui.Pill(TreeIds.DisplayName(id) + "  " + Math.Round(pct) + "%", pct >= 100 ? "Good" : "Text", pct >= 100 ? "GoodBg" : "Card2", 12);
                    chip.Margin = new Thickness(0, 0, 8, 6);
                    chip.Padding = new Thickness(10, 3, 10, 3);
                    chips.Children.Add(chip);
                }
            }
        }

        void ReloadMap()
        {
            if (!Ctx.HasHost) return;
            TreeMap map = Ctx.Host.Knowledge.GetTreeMap(mapTree);
            string sig = map == null ? "none" : map.SurveyedUtc.Ticks + ":" + string.Join(",", map.Nodes.Select(n => n.Id + n.Level + n.Max + n.Locked + n.Researching + n.Complete));
            if (sig == mapSignature) return;
            mapSignature = sig;
            mapTable.Clear();
            var info = Txt("MapInfo");
            if (map == null || map.Nodes.Count == 0)
            {
                info.Text = "";
                mapTable.SetEmpty("The " + TreeIds.DisplayName(mapTree) + " tree has not been surveyed yet. The first research run scrolls through it once, reads every node's level and learns the names; this table fills in then.");
                return;
            }
            var goalNodes = new HashSet<string>(draft.Where(g => g.Mode == ResearchModes.Focus && g.FocusNode != null).Select(g => g.FocusNode));
            int maxed = map.Nodes.Count(n => n.Maxed);
            info.Text = map.Nodes.Count + " nodes, " + maxed + " maxed. Surveyed " + Fmt.Ago(map.SurveyedUtc, Ctx.NowUtc) + ". Names come from the game's tree layout; a name read from a node's own panel replaces it.";
            int order = 1;
            foreach (TreeNode n in map.InOrder())
            {
                string stateText, key;
                if (n.Researching) { stateText = "Researching"; key = "AccentText"; }
                else if (n.Complete) { stateText = "Ready to claim"; key = "Warn"; }
                else if (n.Maxed) { stateText = "Maxed"; key = "Good"; }
                else if (n.Locked) { stateText = "Locked"; key = "Muted"; }
                else if (n.LevelUnknown) { stateText = "Level unread"; key = "Warn"; }
                else { stateText = "Available"; key = "Text"; }
                string name = TechTreeNames.Label(n);
                if (goalNodes.Contains(n.Id)) name += "   ★ focus";
                string level = n.Level < 0 ? "?" : n.Level.ToString();
                mapTable.Add(n.Researching ? "Selected" : null, Cell.Of(name, null, n.Researching, n.Id), Cell.Of(order++.ToString(), "Muted"), Cell.Of(level + " / " + (n.Max > 0 ? n.Max.ToString() : "?"), n.Maxed ? "Good" : null), Cell.Of(stateText, key, n.Researching));
            }
        }
    }
}
