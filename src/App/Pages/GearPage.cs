using System;
using System.Collections.Generic;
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
    /// <summary>The last forged item against the equipped one, stat weights, the fairy advisor and the stat roll ranges.</summary>
    public sealed class GearPage : PageBase
    {
        const string Xaml = """
<ScrollViewer xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" VerticalScrollBarVisibility="Auto" Padding="0,0,8,0">
 <StackPanel>
  <Border Style="{DynamicResource CardBorder}">
   <StackPanel>
    <TextBlock Text="LAST FORGED ITEM" Style="{DynamicResource Cap}"/>
    <Grid>
     <Grid.ColumnDefinitions><ColumnDefinition Width="*"/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions>
     <StackPanel>
      <TextBlock x:Name="ItemTitle" Style="{DynamicResource H2}" TextWrapping="Wrap"/>
      <TextBlock x:Name="ItemSwap" FontWeight="SemiBold" FontSize="12.5" TextWrapping="Wrap" Margin="0,2,0,0"/>
      <TextBlock x:Name="ItemSource" Style="{DynamicResource MutedText}" FontSize="12"/>
     </StackPanel>
     <Border x:Name="VerdictPill" Grid.Column="1" CornerRadius="12" Padding="12,3" VerticalAlignment="Top" Margin="12,0,0,0"><TextBlock x:Name="VerdictText" FontWeight="SemiBold"/></Border>
    </Grid>
    <Grid x:Name="Metrics" Margin="0,12,0,0">
     <Grid.ColumnDefinitions><ColumnDefinition Width="*"/><ColumnDefinition Width="10"/><ColumnDefinition Width="*"/><ColumnDefinition Width="10"/><ColumnDefinition Width="*"/></Grid.ColumnDefinitions>
     <Border Background="{DynamicResource Card2}" CornerRadius="8" Padding="14,10">
      <StackPanel><TextBlock Text="DAMAGE PER SECOND" Style="{DynamicResource Cap}" Margin="0,0,0,2"/><TextBlock x:Name="DpsValue" Style="{DynamicResource Big}"/><TextBlock x:Name="DpsSub" Style="{DynamicResource MutedText}" FontSize="12"/></StackPanel>
     </Border>
     <Border Grid.Column="2" Background="{DynamicResource Card2}" CornerRadius="8" Padding="14,10">
      <StackPanel><TextBlock Text="SURVIVABILITY" Style="{DynamicResource Cap}" Margin="0,0,0,2"/><TextBlock x:Name="SurvValue" Style="{DynamicResource Big}"/><TextBlock x:Name="SurvSub" Style="{DynamicResource MutedText}" FontSize="12"/></StackPanel>
     </Border>
     <Border Grid.Column="4" Background="{DynamicResource Card2}" CornerRadius="8" Padding="14,10">
      <StackPanel><TextBlock Text="PVP WIN CHANCE" Style="{DynamicResource Cap}" Margin="0,0,0,2"/><TextBlock x:Name="WinValue" Style="{DynamicResource Big}"/><TextBlock x:Name="WinSub" Style="{DynamicResource MutedText}" FontSize="12"/></StackPanel>
     </Border>
    </Grid>
    <TextBlock x:Name="Explanation" TextWrapping="Wrap" FontWeight="SemiBold" FontSize="14.5" Margin="0,14,0,10"/>
    <StackPanel x:Name="CompareHost"/>
    <TextBlock x:Name="Totals" TextWrapping="Wrap" FontSize="12.5" Margin="8,10,0,0"/>
    <TextBlock x:Name="EstimateNote" Style="{DynamicResource MutedText}" FontSize="11.5" TextWrapping="Wrap" Margin="8,6,0,0"/>
    <TextBlock x:Name="Decision" Style="{DynamicResource MutedText}" FontSize="12" TextWrapping="Wrap" Margin="0,8,0,0"/>
    <WrapPanel x:Name="KeptRow" Margin="0,12,0,0" Visibility="Collapsed">
     <TextBlock Text="Which did you keep?" FontWeight="SemiBold" VerticalAlignment="Center" Margin="0,0,12,6"/>
     <Button x:Name="KeptNew" Content="I kept the new item" Style="{DynamicResource Primary}" MinWidth="140" Margin="0,0,8,6" ToolTip="Your stats are recalculated with the new item, so the next forged item is compared with it (no need to read My stats again)"/>
     <Button x:Name="KeptOld" Content="I kept my old item" Style="{DynamicResource Ghost}" MinWidth="130" Margin="0,0,8,6" ToolTip="Nothing changes: your stats stay as they are"/>
    </WrapPanel>
    <TextBlock x:Name="KeptNote" Style="{DynamicResource MutedText}" FontSize="12" TextWrapping="Wrap"/>
   </StackPanel>
  </Border>

  <Border Style="{DynamicResource CardBorder}">
   <StackPanel>
    <TextBlock Text="WHAT TO KEEP: STAT WEIGHTS" Style="{DynamicResource Cap}"/>
    <TextBlock x:Name="WeightsInfo" Style="{DynamicResource MutedText}" Margin="0,0,0,8"/>
    <StackPanel x:Name="WeightsHost"/>
   </StackPanel>
  </Border>

  <Border Style="{DynamicResource CardBorder}">
   <StackPanel>
    <TextBlock Text="FAIRY ADVISOR" Style="{DynamicResource Cap}"/>
    <TextBlock x:Name="FairyInfo" Style="{DynamicResource MutedText}" Margin="0,0,0,8"/>
    <StackPanel x:Name="FairyHost"/>
    <StackPanel x:Name="FairyWarnings" Margin="0,6,0,0"/>
   </StackPanel>
  </Border>

  <Border Style="{DynamicResource CardBorder}">
   <StackPanel>
    <TextBlock Text="STAT ROLL RANGES" Style="{DynamicResource Cap}"/>
    <TextBlock x:Name="RangesInfo" Style="{DynamicResource MutedText}" Margin="0,0,0,8"/>
    <StackPanel x:Name="RangesHost"/>
  </StackPanel>
  </Border>
 </StackPanel>
</ScrollViewer>
""";

        readonly Table compare, weights, fairies, ranges;
        string compareSignature, rangesSignature;
        StatCard adviceFor;
        string adviceBuild;
        bool computing;
        string adviceMessage;

        public GearPage(UiContext ctx) : base(ctx)
        {
            Root = Ui.Load(Xaml);
            compare = new Table(new TableCol("Stat"), new TableCol("Now", 100, true), new TableCol("With this item", 120, true), new TableCol("Effect", 190, true));
            weights = new Table(new TableCol("#", 34), new TableCol("Substat"), new TableCol("Typical roll", 90, true), new TableCol("DPS", 82, true), new TableCol("Survival", 82, true), new TableCol("Score", 70, true));
            fairies = new Table(new TableCol("#", 34), new TableCol("Fairy", 90), new TableCol("What it does"), new TableCol("DPS", 82, true), new TableCol("Survival", 82, true), new TableCol("", 76));
            ranges = new Table(new TableCol("Substat"), new TableCol("Roll range", 110, true), new TableCol("Typical", 76, true), new TableCol("In game", 116), new TableCol("Note", 210));
            Get<StackPanel>("CompareHost").Children.Add(compare.Panel);
            Get<StackPanel>("WeightsHost").Children.Add(weights.Panel);
            Get<StackPanel>("FairyHost").Children.Add(fairies.Panel);
            Get<StackPanel>("RangesHost").Children.Add(ranges.Panel);
            Get<Button>("KeptNew").Click += (sender, e) => MarkKept(true);
            Get<Button>("KeptOld").Click += (sender, e) => MarkKept(false);
        }

        public override string Title { get { return "Gear"; } }
        public override string[] RequiredNames { get { return new[] { "ItemTitle", "ItemSwap", "VerdictPill", "DpsValue", "SurvValue", "WinValue", "Explanation", "CompareHost", "Totals", "EstimateNote", "KeptRow", "KeptNew", "KeptOld", "KeptNote", "WeightsHost", "FairyHost", "RangesHost" }; } }

        sealed class View
        {
            public string Title, Swap, Source, Verdict, Explanation, Decision, EstimateNote, Totals;
            public double? Dps, DpsLow, DpsHigh, Surv, SurvLow, SurvHigh, Win;
            // 0.4.1: the stat lines grouped under Damage per second / Survivability / No effect (GearLayout), each stat once.
            public List<GearLayoutRow> Rows = new List<GearLayoutRow>();
            public string Signature;
        }

        public override void Reload()
        {
            if (!Ctx.HasHost) return;
            View v = BuildView();
            ShowCompare(v);
            ShowKept(v.Title != null ? Ctx.Host.Knowledge.Gear : null);
            Knowledge k = Ctx.Host.Knowledge;
            EnsureAdvice(k.OwnCard);
            ShowRanges();
        }

        // ------------------------------------------------------------------ forged item

        View BuildView()
        {
            GearCompare g = Ctx.Host.Knowledge.Gear;
            DateTime now = Ctx.NowUtc;
            var v = new View();
            if (g != null && g.New != null)
            {
                v.Title = ItemName(g.New);
                v.Source = "Seen " + Fmt.Ago(g.CapturedUtc, now) + (g.Passive ? " · you opened it yourself (Anvil Aide only read the screen)" : " · forged by Anvil Aide");
                v.Verdict = g.Verdict;
                v.Decision = BattleGear.DecisionLine(g);
                v.Swap = GearLayout.Swap(g.Equipped, g.New);
                ItemDeltaResult d = g.Delta;
                if (d != null)
                {
                    v.Dps = d.DpsChangePercent; v.DpsLow = d.DpsChangeLow; v.DpsHigh = d.DpsChangeHigh;
                    v.Surv = d.SurvivabilityChangePercent; v.SurvLow = d.SurvivabilityChangeLow; v.SurvHigh = d.SurvivabilityChangeHigh;
                    if (d.WinProbabilityBefore.HasValue && d.WinProbabilityAfter.HasValue) v.Win = (d.WinProbabilityAfter.Value - d.WinProbabilityBefore.Value) * 100;
                    // The owner, 2026-11-19, of the old paragraph: "This is a large block of text that needs to be easier to read".
                    v.Explanation = GearLayout.Headline(d);
                    StatCard own = Ctx.Host.Knowledge.OwnCard;
                    v.Totals = GearLayout.Totals(d, own != null && own.Fairy != null ? own.Fairy.Name : null);
                    v.EstimateNote = GearLayout.Footnote(d);
                }
                v.Rows = GearLayout.Rows(d, g.Equipped, g.New);
            }
            else
            {
                GearReport r = Ctx.Host.GetGearCompare();
                if (r == null || !r.HasItem) return v;
                v.Title = r.ItemName + (string.IsNullOrEmpty(r.Age) ? "" : " (" + r.Age + (r.Level > 0 ? ", Lv. " + r.Level : "") + ")") + (string.IsNullOrEmpty(r.PrimaryText) ? "" : "  ·  " + r.PrimaryText);
                v.Source = r.CapturedMs.HasValue ? "Seen " + Fmt.Ago(Ctx.ToUtc(r.CapturedMs.Value), now) : "";
                v.Verdict = r.Verdict == "equip" ? "better" : r.Verdict == "keep" ? "worse" : r.Verdict;
                v.Dps = r.DpsChangePercent; v.Surv = r.SurvivabilityChangePercent; v.Win = r.WinChangePercent;
                v.Explanation = r.Note;
                v.EstimateNote = r.Estimate ? "Estimate: based on your current stats; skills are not simulated." : "";
                foreach (GearChange c in r.Changes)
                    v.Rows.Add(new GearLayoutRow { Stat = c.Stat, Now = Fmt.Number(c.Old, 1) + "%", With = Fmt.Number(c.New, 1) + "%", Effect = c.New - c.Old,
                        EffectText = (c.New - c.Old >= 0 ? "+" : "") + Fmt.Number(c.New - c.Old, 1) + " pts" });
            }
            v.Signature = v.Title + "|" + v.Dps + v.Surv + v.Win + "|" + v.Totals + "|" + string.Join(";", v.Rows.Select(r => r.Group + "," + r.Stat + "," + r.Now + "," + r.With + "," + r.EffectText + "," + r.Also));
            return v;
        }

        static string ItemName(ItemCard c)
        {
            var extra = new List<string>();
            if (!string.IsNullOrEmpty(c.Age)) extra.Add(c.Age);
            if (c.Level > 0) extra.Add("Lv. " + c.Level);
            string primary = c.PrimaryValue > 0 ? "  ·  " + Fmt.Amount(c.PrimaryValue) + " " + (c.PrimaryStat ?? "") + (c.Weapon != WeaponKind.Unknown ? " (" + c.Weapon.ToString().ToLowerInvariant() + ")" : "") : "";
            return (string.IsNullOrEmpty(c.Name) ? "Forged item" : c.Name) + (extra.Count > 0 ? " (" + string.Join(", ", extra) + ")" : "") + primary;
        }

        void ShowCompare(View v)
        {
            bool has = v.Title != null;
            Get<Grid>("Metrics").Visibility = has ? Visibility.Visible : Visibility.Collapsed;
            if (!has)
            {
                Txt("ItemTitle").Text = "No forged item seen yet";
                Txt("ItemSource").Text = "When the forged-item popup is on screen (Anvil Aide's own forge, or you tapping the anvil) both cards are read and compared here.";
                Get<Border>("VerdictPill").Visibility = Visibility.Collapsed;
                Txt("ItemSwap").Text = "";
                Txt("Explanation").Text = "";
                Txt("Totals").Text = "";
                Txt("EstimateNote").Text = "";
                Txt("Decision").Text = "";
                if (compareSignature != "none") { compareSignature = "none"; compare.Clear(); }
                return;
            }
            Txt("ItemTitle").Text = v.Title;
            Txt("ItemSource").Text = v.Source;
            var pill = Get<Border>("VerdictPill");
            var pillText = Txt("VerdictText");
            pill.Visibility = Visibility.Visible;
            string vt, bg, fg;
            switch (v.Verdict)
            {
                case "better": vt = "Better: worth equipping"; bg = "GoodBg"; fg = "Good"; break;
                case "worse": vt = "Worse: keep yours"; bg = "BadBg"; fg = "Bad"; break;
                case "mixed": vt = "Mixed: a trade-off"; bg = "WarnBg"; fg = "Warn"; break;
                default: vt = "Not enough information"; bg = "BtnBg"; fg = "Muted"; break;
            }
            pillText.Text = vt;
            Ui.Ref(pill, Border.BackgroundProperty, bg);
            Ui.Ref(pillText, TextBlock.ForegroundProperty, fg);

            Metric("DpsValue", "DpsSub", v.Dps, v.DpsLow, v.DpsHigh, "the damage");
            Metric("SurvValue", "SurvSub", v.Surv, v.SurvLow, v.SurvHigh, "the time to defeat");
            var win = Txt("WinValue");
            if (v.Win.HasValue) { win.Text = (v.Win.Value > 0 ? "+" : "") + Fmt.Number(v.Win.Value, 1) + " pts"; Ui.Ref(win, TextBlock.ForegroundProperty, Ui.ChangeKey(v.Win.Value)); Txt("WinSub").Text = "against the last scanned opponents"; }
            else { win.Text = "-"; Ui.Ref(win, TextBlock.ForegroundProperty, "Muted"); Txt("WinSub").Text = "not computed for this item"; }

            Txt("ItemSwap").Text = v.Swap ?? "";
            Txt("ItemSwap").Visibility = string.IsNullOrEmpty(v.Swap) ? Visibility.Collapsed : Visibility.Visible;
            Txt("Explanation").Text = v.Explanation ?? "";
            Txt("Totals").Text = v.Totals ?? "";
            Txt("Totals").Visibility = string.IsNullOrEmpty(v.Totals) ? Visibility.Collapsed : Visibility.Visible;
            Txt("EstimateNote").Text = v.EstimateNote ?? "";
            Txt("Decision").Text = v.Decision ?? "";
            if (compareSignature != v.Signature)
            {
                compareSignature = v.Signature;
                compare.Clear();
                string group = null;
                foreach (GearLayoutRow r in v.Rows)
                {
                    if (r.Group != null && r.Group != group)
                    {
                        group = r.Group;
                        double? total = group == GearLayout.DpsGroup ? v.Dps : group == GearLayout.SurvGroup ? v.Surv : null;
                        compare.Add("BtnBg", Cell.Of(group.ToUpperInvariant(), "Muted", true), "", "",
                            total.HasValue ? Cell.Of(ItemDeltaText.Signed(total.Value) + " in all", Ui.ChangeKey(total.Value), true) : Cell.Of(""));
                    }
                    compare.Row(Cell.Of(r.Stat, r.Group == GearLayout.NoEffectGroup ? "Muted" : null, r.IsPrimary), Cell.Of(r.Now, "Muted"), Cell.Of(r.With), EffectElement(r));
                }
                compare.SetEmpty("No stat lines were read.");
            }
        }

        /// <summary>The Effect cell: the row's own effect in colour, and its smaller effect on the other measure underneath in grey.</summary>
        static FrameworkElement EffectElement(GearLayoutRow r)
        {
            bool none = r.Group == GearLayout.NoEffectGroup;
            var panel = new StackPanel();
            var main = Ui.Text(r.EffectText ?? "", none ? "Muted" : Ui.ChangeKey(r.Effect), !none, none ? 11.5 : 0, none);
            main.HorizontalAlignment = HorizontalAlignment.Right;
            main.TextAlignment = TextAlignment.Right;
            panel.Children.Add(main);
            if (r.Also != null)
            {
                var also = Ui.Text(r.Also, "Muted", false, 11);
                also.HorizontalAlignment = HorizontalAlignment.Right;
                panel.Children.Add(also);
            }
            return panel;
        }

        // ------------------------------------------------------------------ which did you keep (0.4.1)

        /// <summary>
        /// The "Which did you keep?" buttons under the comparison: shown for an item compared on this PC that Auto forge gear did not decide itself,
        /// with the answer given so far. Keeping the new item makes the engine recalculate the own stat card (BattleGear.MarkKept).
        /// </summary>
        void ShowKept(GearCompare g)
        {
            var row = Get<WrapPanel>("KeptRow");
            var note = Txt("KeptNote");
            if (g == null || g.New == null || g.Equipped == null) { row.Visibility = Visibility.Collapsed; note.Text = ""; return; }
            string problem = BattleGear.KeepProblem(g);
            row.Visibility = problem == null ? Visibility.Visible : Visibility.Collapsed;
            if (problem != null) { note.Text = ""; return; }
            bool keptNew = g.Kept == BattleGear.KeptNew, keptOld = g.Kept == BattleGear.KeptOld;
            var bNew = Get<Button>("KeptNew");
            var bOld = Get<Button>("KeptOld");
            bNew.Content = keptNew ? "\u2713 I kept the new item" : "I kept the new item";
            bOld.Content = keptOld ? "\u2713 I kept my old item" : "I kept my old item";
            bNew.IsEnabled = !keptNew;
            bOld.IsEnabled = !keptOld;
            note.Text = g.Kept == null
                ? "Tell Anvil Aide which one you kept in the game. The new item updates your stats here at once (an estimate until My stats reads them again), so the next item is compared with what you wear."
                : (g.KeptUtc.HasValue ? "Answered " + Fmt.Ago(g.KeptUtc.Value, Ctx.NowUtc) + ". " : "") + "Changed your mind? Press the other button.";
        }

        void MarkKept(bool keptNew)
        {
            if (!Ctx.HasHost) return;
            CommandResult r = Ctx.Host.MarkGearKept(keptNew);
            Ctx.SetStatus(r == null ? "No answer from the engine." : r.Message, r == null || !r.Ok);
            Reload();
        }

        /// <summary>The line under a metric: "estimate" alone when the band's ends agree; from +100% up also "about 58x".</summary>
        internal static string MetricSub(double value, double? low, double? high, string multipleWords)
        {
            string text = low.HasValue && high.HasValue && Math.Abs(high.Value - low.Value) > 0.05 ? "estimate, between " + ItemDeltaText.Signed(low.Value) + " and " + ItemDeltaText.Signed(high.Value) : "estimate";
            if (value >= 100) text += " · about " + ItemDeltaText.Multiple(value) + " " + multipleWords;
            return text;
        }

        void Metric(string valueName, string subName, double? value, double? low, double? high, string multipleWords)
        {
            var t = Txt(valueName);
            if (!value.HasValue) { t.Text = "-"; Ui.Ref(t, TextBlock.ForegroundProperty, "Muted"); Txt(subName).Text = "not computed"; return; }
            t.Text = ItemDeltaText.Signed(value.Value);
            Ui.Ref(t, TextBlock.ForegroundProperty, Ui.ChangeKey(value.Value));
            Txt(subName).Text = MetricSub(value.Value, low, high, multipleWords);
        }

        // ------------------------------------------------------------------ weights and fairies (computed off the UI thread)

        void EnsureAdvice(StatCard own)
        {
            if (own == null)
            {
                if (adviceFor != null || adviceMessage == null)
                {
                    adviceFor = null;
                    weights.Clear(); fairies.Clear();
                    weights.SetEmpty("Needs your stats first: the My stats task reads them from your profile.");
                    fairies.SetEmpty("Needs your stats first.");
                    Txt("WeightsInfo").Text = "How much one typical roll of each substat is worth to your build.";
                    Txt("FairyInfo").Text = "Which season fairy suits your build.";
                    Get<StackPanel>("FairyWarnings").Children.Clear();
                    adviceMessage = "none";
                }
                return;
            }
            // The build chosen in Settings > Stat goals (auto: the weapon on the card) decides whether Ranged or Melee Damage is weighed.
            GoalOptions goals = Ctx.Host.GetSettings().Automation.Goals ?? new GoalOptions();
            goals.Normalize();
            if ((ReferenceEquals(own, adviceFor) && goals.Weapon == adviceBuild) || computing) return;
            computing = true;
            adviceFor = own;
            adviceBuild = goals.Weapon;
            Txt("WeightsInfo").Text = "Calculating...";
            Txt("FairyInfo").Text = "Calculating...";
            StatCard card = goals.CardFor(own);
            Task.Run(() =>
            {
                List<StatWeight> w = null; FairyAdvice f = null; string error = null;
                try { w = StatWeights.Compute(card); f = FairyAdvisor.Compare(card); }
                catch (Exception ex) { error = ex.Message; Log.Error("Gear advice failed", ex); }
                Ctx.Dispatcher.BeginInvoke(new Action(() => { computing = false; ShowAdvice(card, w, f, error); }));
            });
        }

        void ShowAdvice(StatCard card, List<StatWeight> w, FairyAdvice f, string error)
        {
            adviceMessage = "shown";
            weights.Clear();
            fairies.Clear();
            var warnings = Get<StackPanel>("FairyWarnings");
            warnings.Children.Clear();
            if (error != null)
            {
                Txt("WeightsInfo").Text = "Could not calculate: " + error;
                Txt("FairyInfo").Text = "Could not calculate: " + error;
                return;
            }
            Txt("WeightsInfo").Text = "Ranked by the geometric mean of the damage-per-second and survivability gain from one typical roll, for your stats from " + (card.CapturedUtc == default(DateTime) ? "the last read" : Fmt.Ago(card.CapturedUtc, Ctx.NowUtc))
                + (adviceBuild != null && adviceBuild != GoalOptions.WeaponAuto ? ", as a " + adviceBuild + " build (Settings, Stat goals)" : "") + ". Use the top of the list for the game's Auto Forge keep filter.";
            foreach (StatWeight s in w)
            {
                string note = s.Simulated ? null : (s.Note ?? "not simulated");
                weights.Row(Cell.Of(s.Rank.ToString(), "Muted"), Cell.Of(s.Stat, s.Simulated ? null : "Muted", s.Rank <= 3 && s.Simulated, note),
                    Cell.Of(Fmt.Number(s.Step, 1) + "%", "Muted", false, "Range " + Fmt.Number(s.RollMin, 0) + " to " + Fmt.Number(s.RollMax, 0) + "%"),
                    s.Simulated ? Cell.Of(Fmt.Signed(s.DpsGainPercent, 2), Ui.ChangeKey(s.DpsGainPercent)) : Cell.Of("-", "Muted"),
                    s.Simulated ? Cell.Of(Fmt.Signed(s.SurvivabilityGainPercent, 2), Ui.ChangeKey(s.SurvivabilityGainPercent)) : Cell.Of("-", "Muted"),
                    s.Simulated ? Cell.Of(Fmt.Number(s.Score, 2), null, s.Rank <= 3) : Cell.Of("-", "Muted"));
            }
            weights.SetEmpty("The card has no Total Damage or Total Health, so nothing can be weighed.");

            if (f == null || f.Options.Count == 0)
            {
                Txt("FairyInfo").Text = f == null ? "" : (f.Explanation ?? "No fairy comparison is possible yet.");
            }
            else
            {
                Txt("FairyInfo").Text = f.Explanation ?? "";
                foreach (FairyOption o in f.Options)
                {
                    FrameworkElement tag = o.IsCurrent ? Ui.Pill("CURRENT", "Muted", "BtnBg", 10) : o == f.Best ? Ui.Pill("BEST", "AccentFg", "Accent", 10) : (FrameworkElement)Ui.Text("", "Muted");
                    fairies.Add(o == f.Best ? "Selected" : null, Cell.Of(o.Rank.ToString(), "Muted"), Cell.Of(o.Name + (o.Level > 0 ? " " + o.Level : ""), null, o == f.Best, o.Explanation),
                        Cell.Of(o.Description ?? "", "Muted", false, o.Explanation), Cell.Of(Fmt.Signed(o.DpsChangePercent, 1), Ui.ChangeKey(o.DpsChangePercent)),
                        Cell.Of(Fmt.Signed(o.SurvivabilityChangePercent, 1), Ui.ChangeKey(o.SurvivabilityChangePercent)), tag);
                }
                foreach (string warning in f.Warnings)
                {
                    var t = Ui.Text("• " + warning, "Muted", false, 12, true);
                    t.Margin = new Thickness(0, 0, 0, 3);
                    warnings.Children.Add(t);
                }
            }
            fairies.SetEmpty("No fairy comparison is possible yet.");
        }

        // ------------------------------------------------------------------ roll ranges

        void ShowRanges()
        {
            StatRangeTable t = Ctx.Host.GetStatRanges();
            string sig = t == null ? "none" : t.GameDataVersion + "|" + t.Rows.Count;
            if (sig == rangesSignature) return;
            rangesSignature = sig;
            ranges.Clear();
            if (t == null) { ranges.SetEmpty("No range table is available."); return; }
            Txt("RangesInfo").Text = "Game data version " + t.GameDataVersion + ". Source: " + t.Source + ". Re-check after every game update.";
            foreach (StatRangeRow r in t.Rows)
                ranges.Row(Cell.Of(r.Stat), Cell.Of(Fmt.Number(r.Min, 0) + " to " + Fmt.Number(r.Max, 0) + (r.Unit ?? ""), null, true), Cell.Of(Fmt.Number((r.Min + r.Max) / 2, 1) + (r.Unit ?? ""), "Muted"),
                    Cell.Of(r.Confirmed ? "confirmed" : "not confirmed", r.Confirmed ? "Good" : "Warn"), Cell.Of(r.Note ?? "", "Muted", false, r.Note));
        }
    }
}
