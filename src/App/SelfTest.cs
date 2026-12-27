using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using AnvilAide.Core;
using AnvilAide.Remote;
using AnvilAide.Tasks;

namespace AnvilAide.App
{
    /// <summary>
    /// Headless checks and screenshot runs for the window, always over <see cref="DemoDesktopHost"/> and a scratch data folder:
    /// <c>--self-test-ui</c> loads every XAML, checks the named controls, walks every tab and exits 0 or 1;
    /// <c>--demo-shots folder [WxH] [light|dark]</c> renders every tab to PNG files. Neither touches BlueStacks or the real data.
    /// </summary>
    public static class SelfTest
    {
        static readonly string[] ShellNames =
        {
            "Logo", "VersionText", "ChangelogButton", "Transfer", "Restart", "CloseGame", "ExitApp", "StatePill", "StateText", "ActivityText", "StartStop", "Play30", "Play60", "Play120",
            "ResumeButton", "Banner", "BannerText", "BannerTeach", "BannerResume", "Tabs", "TabDashboard", "TabResearch", "TabPvp", "TabGear", "TabPets", "TabMounts", "TabClan", "TabWar", "TabTeach", "TabPhone", "TabSettings", "TabLog",
            "EngineError", "EngineErrorText", "EngineErrorDetail", "EngineErrorCopy", "EngineErrorRestart", "Status"
        };

        static void Flush(DispatcherPriority priority = DispatcherPriority.ApplicationIdle)
        {
            Dispatcher.CurrentDispatcher.Invoke(priority, new Action(() => { }));
        }

        static void Pump(int milliseconds)
        {
            DateTime end = DateTime.UtcNow.AddMilliseconds(milliseconds);
            while (DateTime.UtcNow < end) { Flush(); Thread.Sleep(30); }
        }

        static void ShowOffscreen(Window w)
        {
            w.WindowStartupLocation = WindowStartupLocation.Manual;
            w.Left = -32000; w.Top = 0;
            w.ShowInTaskbar = false;
            w.ShowActivated = false;
            w.Show();
        }

        // ------------------------------------------------------------------ --self-test-ui

        static void CheckLog(Action<bool, string> check)
        {
            var view = new LogView(new UiContext());
            var search = (TextBox)view.Root.FindName("LogSearch");
            var problems = (CheckBox)view.Root.FindName("LogProblems");
            var list = (ListBox)view.Root.FindName("LogList");
            var count = (TextBlock)view.Root.FindName("LogCount");
            var copy = (Button)view.Root.FindName("CopyLog");
            var filter = (ComboBox)view.Root.FindName("LogFilter");
            var reset = (Button)view.Root.FindName("ResetLog");
            var follow = (CheckBox)view.Root.FindName("FollowLog");
            follow.IsChecked = false;
            search.Text = "  hammer [1]  ";
            problems.IsChecked = true;
            filter.SelectedItem = filter.Items.Cast<ComboBoxItem>().Single(item => (string)item.Tag == LogTopics.App);
            view.AddEntries(new LogPage { LastId = 3, Entries = {
                new LogLine { Level = "Warn", Message = "HAMMER [1] missing", Topic = LogTopics.App },
                new LogLine { Level = "Info", Message = "Hammer [1]", Topic = LogTopics.App },
                new LogLine { Level = "Error", Message = "Hammer [1]", Topic = LogTopics.Other }
            } });
            check(list.Items.Count == 1 && copy.IsEnabled, "Find combines literal text, task and warnings");
            var batch = new LogPage { LastId = LogView.MaxKept + 1 };
            for (int i = 0; i < LogView.MaxKept - 2; ++i) batch.Entries.Add(new LogLine { Message = "ordinary" });
            view.AddEntries(batch);
            check(list.Items.Count == 0 && !copy.IsEnabled && count.Text.StartsWith("0 matches"), "expired match leaves the visible log");
            reset.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            check(list.Items.Count == LogView.MaxLines && count.Text.Contains("1500 of 6000") &&
                search.Text == "" && follow.IsChecked == false && !reset.IsEnabled, "reset retains history, limit and follow preference");
            view.AddEntries(new LogPage());
            check(list.Items.Count == 0 && !copy.IsEnabled && count.Text == "0 lines", "empty engine restart clears count and copy");
        }

        public static int Run(Action<string> write)
        {
            int checks = 0, failed = 0;
            Action<bool, string> check = (ok, what) =>
            {
                checks++;
                if (!ok) { failed++; write("FAIL: " + what); }
            };
            string root = Path.Combine(Path.GetTempPath(), "AnvilAide-selftest");
            try
            {
                Directory.CreateDirectory(root);
                Paths.UseRoot(root);
                Log.Configure(Paths.Logs);

                // Pure helpers.
                check(Fmt.Amount(339e6) == "339m", "Fmt.Amount(339e6) = " + Fmt.Amount(339e6));
                check(Fmt.Amount(4.1e6) == "4.1m", "Fmt.Amount(4.1e6) = " + Fmt.Amount(4.1e6));
                check(Fmt.Signed(4.6) == "+4.6%" && Fmt.Signed(-1.84) == "-1.8%" && Fmt.Signed(0.01) == "0%", "Fmt.Signed");
                check(Fmt.Duration(TimeSpan.FromMinutes(75)) == "1h 15m", "Fmt.Duration = " + Fmt.Duration(TimeSpan.FromMinutes(75)));
                // Number boxes: grouping and k/m/b suffixes for whole numbers (500,000 used to save 500), comma decimals elsewhere, no silent guesses.
                Func<string, bool, string> parsed = (text, whole) =>
                {
                    double v; string problem = SettingsPage.ParseNumber(text, whole, out v);
                    return problem != null ? "!" : v.ToString("R", CultureInfo.InvariantCulture);
                };
                check(parsed("500,000", true) == "500000" && parsed("1,000,000", true) == "1000000" && parsed("1,000", true) == "1000", "number box: comma grouping");
                check(parsed("500 000", true) == "500000" && parsed("500 000", true) == "500000" && parsed("1.000.000", true) == "1000000", "number box: space and dot grouping");
                check(parsed("500", true) == "500" && parsed(" 1000 ", true) == "1000" && parsed("0", true) == "0", "number box: plain whole numbers");
                check(parsed("500k", true) == "500000" && parsed("1.5m", true) == "1500000" && parsed("2B", true) == "2000000000" && parsed("1,5m", true) == "1500000", "number box: k/m/b suffixes");
                check(parsed("500.000", true) == "!" && parsed("1.500k", true) == "!", "number box: 500.000 is ambiguous and refused");
                check(parsed("1,50", true) == "!" && parsed("12,34,567", true) == "!" && parsed("1.5", true) == "!" && parsed("1.0001k", true) == "!" && parsed("abc", true) == "!" && parsed("", true) == "!" && parsed("-5", true) == "!",
                    "number box: malformed whole numbers are refused");
                check(parsed("1,500k", true) == "!" && parsed("1,5k", true) == "1500", "number box: 1,500k is ambiguous and refused, 1,5k is not");
                check(parsed(new string('9', 30), true) == "!" && parsed(new string('9', 25) + "k", true) == "!" && parsed(new string('9', 20) + "b", true) == "!", "number box: a huge number is refused, not an exception");
                check(parsed("7,5", false) == "7.5" && parsed("7.5", false) == "7.5" && parsed("0.5", false) == "0.5" && parsed("12", false) == "12" && parsed("5k", false) == "!", "number box: decimal fields keep the comma-as-decimal rule");
                var report = new ClanReport
                {
                    Available = true, ScannedMs = Epoch.Ms(DateTime.UtcNow),
                    Members = new List<ClanMemberRow> { new ClanMemberRow { Name = "=HYPERLINK(\"x\")", Role = "Member, \"quoted\"", Power = 1.5e6, LastActiveText = "2d ago", InactiveDays = 2, Inactive = false } }
                };
                string csv = ClanPage.BuildCsv(report, false);
                check(csv.Contains("'=HYPERLINK") && csv.Contains("\"Member, \"\"quoted\"\"\""), "CSV escaping / formula guard: " + csv.Replace("\n", "|"));

                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                // Without Application.Run there is no dispatcher context, so awaits would resume on the thread pool.
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));

                // The engine-failure window.
                CheckLog(check);
                var failedWindow = new AppWindow(null, "NotImplementedException: The engine is not built yet.\r\n   at ...", true);
                failedWindow.TrayEnabled = false;
                check(((Border)failedWindow.Window.FindName("EngineError")).Visibility == Visibility.Visible, "engine error panel is shown when the host is null");
                check(((TabControl)failedWindow.Window.FindName("Tabs")).Visibility == Visibility.Collapsed, "tabs are hidden when the host is null");
                ShowOffscreen(failedWindow.Window); Flush();
                check(((FrameworkElement)failedWindow.Window.FindName("EngineError")).ActualHeight > 40, "engine error panel has a size");
                failedWindow.ForceClose();

                foreach (string mode in new[] { "dark", "light" })
                {
                    var host = new DemoDesktopHost(false, mode == "light" ? "Dungeon screen not recognised. Anvil Aide paused (demo)." : null);
                    var w = new AppWindow(host, null, true);
                    w.TrayEnabled = false;
                    w.Context.Prefs.Theme = mode;
                    Theme.Apply(w.Window.Resources, mode);
                    foreach (string name in ShellNames) check(w.Window.FindName(name) != null, "shell control '" + name + "' (" + mode + ")");
                    check(w.Pages.Count == 12, "12 pages (" + mode + "), got " + w.Pages.Count);
                check(w.Pages[4].Title == "Pets" && ((TabItem)w.Window.FindName("TabPets")).Header.ToString() == "Pets", "the Pets tab comes right after the Gear tab (" + mode + ")");
                    check(w.Pages[5].Title == "Mounts" && ((TabItem)w.Window.FindName("TabMounts")).Header.ToString() == "Mounts", "the Mounts tab comes right after the Pets tab (" + mode + ")");
                    foreach (PageBase p in w.Pages)
                        foreach (string name in p.RequiredNames) check(p.Root.FindName(name) != null, p.Title + " page control '" + name + "' (" + mode + ")");

                    w.Window.Width = 980; w.Window.Height = 720;
                    ShowOffscreen(w.Window);
                    Pump(300);
                    var tabs = (TabControl)w.Window.FindName("Tabs");
                    for (int i = 0; i < w.Pages.Count; i++)
                    {
                        tabs.SelectedIndex = i;
                        Pump(150);
                        PageBase p = w.Pages[i];
                        check(p.Root.ActualWidth > 200 && p.Root.ActualHeight > 100, p.Title + " page has a size (" + mode + "): " + p.Root.ActualWidth + "x" + p.Root.ActualHeight);
                    }
                    // Wait for the stat weights and fairy advice (computed off the UI thread).
                    tabs.SelectedIndex = 3; Pump(2500);

                    var settings = (SettingsPage)w.Pages[10];
                    check(settings.FieldCount >= 30, "settings form has its fields: " + settings.FieldCount);
                    // 0.3.16: every settings card opens and closes from its heading (nothing is saved to ui.json here).
                    check(settings.SectionCount >= 7, "settings sections: " + settings.SectionCount);
                    settings.SetAllSections(true, false); Pump(50);
                    check(settings.OpenSectionCount == settings.SectionCount, "Open all opens every settings section: " + settings.OpenSectionCount);
                    settings.SetAllSections(false, false); Pump(50);
                    check(settings.OpenSectionCount == 0, "Close all closes every settings section: " + settings.OpenSectionCount);
                    // 0.5.1: each task's settings moved to its Dashboard card; Settings keeps the stat goals and what belongs to no single task.
                    var checkLabels = FindChecks(settings.Root).Select(LabelOf).ToList();
                    check(checkLabels.Contains("Also use my goals when Auto forge gear decides to equip or sell") && checkLabels.Contains("Dry run")
                        && !checkLabels.Contains("Scan my pets and recommend the best three") && !checkLabels.Contains("Forge gear automatically") && !checkLabels.Contains("Track clan activity"),
                        "settings keeps the goal and safety switches, the task switches are gone from it (" + mode + ")");
                    var settingsText = AllText(settings.Root);
                    check(settingsText.Contains(SettingsPage.GoalsCaption) && !settingsText.Contains("PETS AND EGGS") && !settingsText.Contains("AUTO FORGE GEAR") && !settingsText.Contains("DUNGEONS"),
                        "settings has the Stat goals section and no task sections (" + mode + ")");
                    // 0.5.1: the Dashboard's task cards open to their settings; the pet scan is on the Eggs card and has no card of its own.
                    {
                        var dash = (DashboardPage)w.Pages[0];
                        var cardIds = dash.Switches.Keys.ToList();
                        check(!cardIds.Contains(TaskIds.Pets) && cardIds.Contains(TaskIds.Eggs) && cardIds.Contains(TaskIds.Mounts), "the Pets task has no card; Eggs and Mounts have theirs (" + mode + ")");
                        check(cardIds.All(id => dash.CardBody(id) != null && !dash.IsCardOpen(id)), "every task card has a settings panel and starts closed (" + mode + ")");
                        check(dash.CardFieldCount >= 35, "the task cards hold the task settings: " + dash.CardFieldCount);
                        dash.SetAllCards(true); Pump(50);
                        check(cardIds.All(dash.IsCardOpen), "every task card opens (" + mode + ")");
                        dash.SetAllCards(false); Pump(50);
                        check(cardIds.All(id => !dash.IsCardOpen(id)), "every task card closes (" + mode + ")");
                        var eggLabels = FindChecks(dash.CardBody(TaskIds.Eggs)).Select(LabelOf).ToList();
                        check(eggLabels.Contains("Scan my pets and recommend the best three") && eggLabels.Contains("Equip the best pets by itself after each scan") && dash.ScanPetsButton != null,
                            "the Eggs card has the pet scan switch, pet equip and Scan pets now (" + mode + ")");
                        var forgeLabels = FindChecks(dash.CardBody(TaskIds.Forge)).Select(LabelOf).ToList();
                        check(forgeLabels.Contains("Compare forged items with my gear") && AllText(dash.CardBody(TaskIds.Forge)).Contains("Hammers to keep"), "the Auto forge gear card has its options (" + mode + ")");
                        check(AllText(dash.CardBody(TaskIds.Dungeons)).Contains("Failed attempts per dungeon per day") && AllText(dash.CardBody(TaskIds.Pvp)).Contains("Tickets to leave unspent"),
                            "the Dungeons and PvP cards have their options (" + mode + ")");
                        check(w.Context.OpenTaskCard(TaskIds.Pets) && tabs.SelectedIndex == 0 && dash.IsCardOpen(TaskIds.Eggs), "opening the pet scan's card opens the Eggs card on the Dashboard (" + mode + ")");
                        dash.SetAllCards(false); Pump(50);

                        // An edit on a card marks the Dashboard unsaved; Revert puts it back; Save writes only that field.
                        CheckBox equipPets = FindChecks(dash.CardBody(TaskIds.Eggs)).FirstOrDefault(c => LabelOf(c) == "Equip the best pets by itself after each scan");
                        if (equipPets != null)
                        {
                            bool was = host.GetSettings().Automation.Pets.AutoEquip;
                            check(!dash.Dirty && equipPets.IsChecked == was, "the Eggs card starts clean and shows the saved value (" + mode + ")");
                            Toggle(equipPets);
                            check(dash.Dirty, "a task card edit marks the Dashboard unsaved (" + mode + ")");
                            dash.Tick();
                            check(dash.Dirty && equipPets.IsChecked == !was, "a refresh keeps an unsaved card edit (" + mode + ")");
                            check(dash.SavePending() && !dash.Dirty && host.GetSettings().Automation.Pets.AutoEquip == !was, "saving the card writes the setting to the host (" + mode + ")");
                            Toggle(equipPets);
                            check(dash.SavePending() && host.GetSettings().Automation.Pets.AutoEquip == was, "the card's setting is saved back (" + mode + ")");
                        }
                        else check(false, "the Eggs card has the pet equip check box (" + mode + ")");
                    }
                    check(settingsText.Contains("Add goal") && settingsText.Contains("My build"), "the Stat goals section has its Add goal button and the ranged or melee choice (" + mode + ")");
                    // The Pets tab's Edit goals opens Settings at Stat goals.
                    Click(w.Pages[4].Root, "EditGoals"); Pump(100);
                    check(tabs.SelectedIndex == 10 && settings.OpenSectionCount == 1, "Edit goals on the Pets tab opens Settings at Stat goals (" + mode + "): tab " + tabs.SelectedIndex + ", open " + settings.OpenSectionCount);
                    check(!settings.Dirty, "opening the goals section does not mark settings dirty (" + mode + ")");
                    settings.SetAllSections(false, false); Pump(50);
                    tabs.SelectedIndex = 3; Pump(200);
                    var research = (ResearchPage)w.Pages[1];
                    var goals = (StackPanel)research.Root.FindName("GoalList");
                    check(goals.Children.Count == 3, "three research goals are listed, got " + goals.Children.Count);
                    var tasks = (StackPanel)w.Pages[0].Root.FindName("TaskList");
                    check(tasks.Children.Count == host.GetStatus().Tasks.Count(t => t.Id != TaskIds.Pets), "a card per task but the pet scan: " + tasks.Children.Count);
                    // Every task row carries a little "i" button with exactly one sentence (TaskInfo), as tooltip and help text.
                    var infoDots = ((DashboardPage)w.Pages[0]).InfoButtons;
                    check(infoDots.Count == tasks.Children.Count, "an info button per task row: " + infoDots.Count);
                    foreach (var dot in infoDots)
                    {
                        string sentence = TaskInfo.For(dot.Key);
                        int words = sentence.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Length;
                        string body = sentence.Length > 0 ? sentence.Substring(0, sentence.Length - 1) : "";
                        check(sentence.Length > 0 && sentence.EndsWith(".") && !body.Contains(". ") && !body.Contains(".") && words <= 30, "task '" + dot.Key + "' has one info sentence: " + sentence);
                        check(dot.Value != null && dot.Value.Focusable && (string)dot.Value.ToolTip == sentence
                            && System.Windows.Automation.AutomationProperties.GetHelpText(dot.Value) == sentence
                            && (System.Windows.Automation.AutomationProperties.GetName(dot.Value) ?? "").StartsWith("What "), "task '" + dot.Key + "' info button: tooltip, help text, name, focusable");
                    }
                    var gearTables = (StackPanel)w.Pages[3].Root.FindName("WeightsHost");
                    check(gearTables.Children.Count > 0, "stat weights table exists");
                    // 0.4.1: "Which did you keep?" under the demo comparison (a passive one, so it can be answered).
                    {
                        var gearPage = w.Pages[3];
                        gearPage.Reload(); Pump(50);
                        var keptRow = (FrameworkElement)gearPage.Root.FindName("KeptRow");
                        var keptNewButton = (Button)gearPage.Root.FindName("KeptNew");
                        check(keptRow.Visibility == Visibility.Visible && keptNewButton.IsEnabled, "the Gear page asks which item was kept (" + mode + ")");
                        double damageBefore = host.Knowledge.OwnCard == null ? 0 : host.Knowledge.OwnCard.TotalDamage;
                        Click(gearPage.Root, "KeptNew"); Pump(50);
                        check(host.Knowledge.Gear.Kept == BattleGear.KeptNew && host.Knowledge.OwnCard.Source == "hypothetical" && host.Knowledge.OwnCard.TotalDamage != damageBefore && !keptNewButton.IsEnabled,
                            "I kept the new item recalculates the stats and marks the answer (" + mode + ")");
                        Click(gearPage.Root, "KeptOld"); Pump(50);
                        check(host.Knowledge.Gear.Kept == BattleGear.KeptOld && host.Knowledge.OwnCard.TotalDamage == damageBefore && keptNewButton.IsEnabled,
                            "I kept my old item restores the stats (" + mode + ")");
                    }
                    var banner = (Border)w.Window.FindName("Banner");
                    check((banner.Visibility == Visibility.Visible) == (mode == "light"), "attention banner follows the host (" + mode + ")");

                    // UI Automation Toggle on the task switches and the page check boxes reaches the same code as a click; a refresh sends nothing.
                    {
                        var dash = (DashboardPage)w.Pages[0];
                        var switches = dash.Switches;
                        string tid = host.GetStatus().Tasks.First().Id;
                        CheckBox sw = switches[tid];
                        bool before = host.GetStatus().Tasks.First(t => t.Id == tid).Enabled;
                        int sent = dash.SwitchCommands;
                        Toggle(sw);
                        check(dash.SwitchCommands == sent + 1 && host.GetStatus().Tasks.First(t => t.Id == tid).Enabled == !before && sw.IsChecked == !before, "UI Automation Toggle on a task switch sends the command (" + mode + ")");
                        Toggle(sw);
                        check(dash.SwitchCommands == sent + 2 && host.GetStatus().Tasks.First(t => t.Id == tid).Enabled == before, "toggling the task switch back sends the opposite command (" + mode + ")");
                        sent = dash.SwitchCommands;
                        host.Execute(RemoteCommands.SetTaskEnabled, UiContext.Args("task", tid, "enabled", !before));
                        w.Context.Status = host.GetStatus();
                        dash.Tick(); Pump(100); dash.Tick();
                        check(sw.IsChecked == !before && dash.SwitchCommands == sent, "a refresh moves the switch to the engine state and sends no command (" + mode + ")");
                        host.Execute(RemoteCommands.SetTaskEnabled, UiContext.Args("task", tid, "enabled", before));
                        w.Context.Status = host.GetStatus();
                        dash.Tick();

                        // Research and Settings: Toggle marks the page dirty; reverting reloads without marking it.
                        tabs.SelectedIndex = 1; Pump(100);
                        var researchBox = (CheckBox)research.Root.FindName("ResearchEnabled");
                        check(!research.Dirty, "research page starts clean (" + mode + ")");
                        Toggle(researchBox);
                        check(research.Dirty, "UI Automation Toggle on 'Keep research running' marks the research page dirty (" + mode + ")");
                        Click(research.Root, "RevertGoals");
                        check(!research.Dirty, "reverting the research page does not mark it dirty (" + mode + ")");
                        tabs.SelectedIndex = 10; Pump(100);
                        CheckBox dryProbe = FindChecks(settings.Root).FirstOrDefault(c => LabelOf(c) == "Dry run");
                        check(!settings.Dirty && dryProbe != null, "settings page starts clean (" + mode + ")");
                        if (dryProbe != null)
                        {
                            bool wasDry = dryProbe.IsChecked == true;
                            Toggle(dryProbe);
                            check(settings.Dirty && dryProbe.IsChecked == !wasDry, "UI Automation Toggle on a settings check box marks the page dirty (" + mode + ")");
                            Click(settings.Root, "RevertSettings");
                            check(!settings.Dirty && dryProbe.IsChecked == wasDry, "reverting settings reloads the box without marking the page dirty (" + mode + ")");
                        }
                    }

                    // View-only boxes follow UI Automation Toggle too.
                    {
                        CheckBox show = FindChecks(settings.Root).FirstOrDefault(c => (c.Content as string) == "Show");
                        var pwd = show == null ? null : ((Panel)show.Parent).Children.OfType<PasswordBox>().FirstOrDefault();
                        check(show != null && pwd != null, "a secret field has its Show box (" + mode + ")");
                        if (show != null && pwd != null)
                        {
                            Toggle(show);
                            check(pwd.Visibility == Visibility.Collapsed, "UI Automation Toggle on Show reveals the secret (" + mode + ")");
                            Toggle(show);
                            check(pwd.Visibility == Visibility.Visible, "toggling Show back hides the secret (" + mode + ")");
                        }
                        var follow = w.Pages.Select(pg => pg.Root.FindName("FollowLog") as CheckBox).FirstOrDefault(c => c != null);
                        check(follow != null, "the Log page has its Follow box (" + mode + ")");
                        if (follow != null) { Toggle(follow); check(follow.IsChecked != true, "UI Automation Toggle on Follow newest changes it (" + mode + ")"); Toggle(follow); }
                    }

                    // Phone page: off by default; turn it on (loopback only), make a PIN, turn it off again.
                    var phone = w.Pages[9];
                    tabs.SelectedIndex = 9; Pump(200);
                    check(!host.Remote.IsRunning, "phone access is off by default");
                    var enable = (CheckBox)phone.Root.FindName("PhoneEnabled");
                    Toggle(enable);   // UI Automation Toggle, as a screen reader would
                        Pump(300);
                    if (host.Remote.IsRunning)
                    {
                        Click(phone.Root, "CreatePin");
                        Pump(300);
                        string digits = ((TextBlock)phone.Root.FindName("PinDigits")).Text;
                        check(digits.Length == 7 && char.IsDigit(digits[0]), "a PIN is shown after Create PIN: '" + digits + "'");
                        Toggle(enable);
                        Pump(200);
                        check(!host.Remote.IsRunning, "phone access stops again");
                    }
                    else check(!string.IsNullOrEmpty(host.Remote.LastError), "phone access that cannot start reports why");

                    // Settings: a check box edit marks the page dirty and Save writes only that field.
                    tabs.SelectedIndex = 10; Pump(200);
                    CheckBox dry = FindChecks(settings.Root).FirstOrDefault(c => LabelOf(c) == "Dry run");
                    check(dry != null, "the Dry run check box exists");
                    if (dry != null)
                    {
                        Toggle(dry);
                        check(settings.Dirty, "editing a setting marks the page dirty");
                        check(settings.SavePending(), "Save settings succeeds");
                        check(host.GetSettings().Automation.DryRun && !settings.Dirty, "the saved setting reached the host");
                    }

                    // Forge: two separate switches (upgrade the forge, auto forge gear), now the switches of their Dashboard cards.
                    {
                        var dash = (DashboardPage)w.Pages[0];
                        CheckBox gear, upgrade;
                        dash.Switches.TryGetValue(TaskIds.Forge, out gear);
                        dash.Switches.TryGetValue(TaskIds.ForgeUpgrade, out upgrade);
                        check(gear != null && upgrade != null, "the Dashboard has the Auto forge gear and Forge upgrade switches");
                        check(!FindChecks(dash.Root).Any(c => (LabelOf(c) ?? "").StartsWith("Run Auto Forge", StringComparison.Ordinal) || (LabelOf(c) ?? "").StartsWith("Decide for me", StringComparison.Ordinal)), "the old Auto Forge and Decide for me controls are gone");
                        if (gear != null && upgrade != null)
                        {
                            check(gear.IsChecked != true && upgrade.IsChecked != true, "both forge switches start off");
                            Toggle(gear);
                            Func<string, bool> on = id => host.GetStatus().Tasks.First(x => x.Id == id).Enabled;
                            check(on(TaskIds.Forge) && !on(TaskIds.ForgeUpgrade), "Auto forge gear is switched on, the forge upgrade stays off");
                            Toggle(gear);
                            Toggle(upgrade);
                            check(on(TaskIds.ForgeUpgrade) && !on(TaskIds.Forge), "the forge upgrade is switched on, Auto forge gear off");
                            Toggle(upgrade);
                            check(!dash.Dirty, "the card switches save at once and leave no unsaved edit");
                        }
                    }

                    // Research: add a goal, save, and the host has four goals.
                    tabs.SelectedIndex = 1; Pump(200);
                    Click(research.Root, "AddGoal");
                    check(research.Dirty, "adding a goal marks the research page dirty");
                    check(research.SavePending() && host.GetSettings().Automation.Research.Goals.Count == 4, "four research goals saved");
                    Pump(200);
                    check(((StackPanel)research.Root.FindName("GoalList")).Children.Count == 4, "the goal list shows four rows");

                    // Log page picked up the host's log.
                    tabs.SelectedIndex = 11; Pump(1300);
                    check(((ListBox)w.Pages[11].Root.FindName("LogList")).Items.Count > 0, "the log page shows entries");

                    // War tab (0.3.6): right after Clan, shows the demo war, steps through its days (0.3.12), and its text helpers follow the clock.
                    var war = (WarPage)w.Pages[7];
                    check(w.Pages[6].Title == "Clan" && war.Title == "War" && ((TabItem)w.Window.FindName("TabWar")).Header.ToString() == "War", "the War tab comes right after the Clan tab (" + mode + ")");
                    // Teach tab (0.6.0): right after War; Record, Run all and Teach this screen are there, and the demo runs nothing.
                    var teach = (TeachPage)w.Pages[8];
                    check(teach.Title == "Teach" && ((TabItem)w.Window.FindName("TabTeach")).Header.ToString() == "Teach", "the Teach tab comes right after the War tab (" + mode + ")");
                    tabs.SelectedIndex = 8; Pump(300);
                    check(((Button)teach.Root.FindName("RecordButton")).Content.ToString() == "Record", "the Teach tab offers Record (" + mode + ")");
                    check(!((Button)teach.Root.FindName("RunAll")).IsEnabled, "Run all is off with no approved routine (" + mode + ")");
                    check(!((Button)teach.Root.FindName("TeachScreenButton")).IsEnabled, "Teach this screen is off until a close button is picked (" + mode + ")");
                    tabs.SelectedIndex = 7; Pump(400);
                    check(((TextBlock)war.Root.FindName("WarTitle")).Text.Contains("EmberHold [HOLD]") && ((TextBlock)war.Root.FindName("WarTitle")).Text.Contains("Cinders [ASHEN]"), "the War tab names both clans (" + mode + ")");
                    check(((TextBlock)war.Root.FindName("WarScore")).Text.Contains("539,175"), "the War tab shows the score (" + mode + ")");
                    string statusLine = ((TextBlock)war.Root.FindName("WarLine")).Text;
                    check(statusLine.Contains("Day 2 of 6") && statusLine.Contains("left") && statusLine.Contains("war points 1 : 0") && statusLine.Contains("Marblehorni"), "the War tab shows the day, the time left, the war points and the MVP: " + statusLine);
                    check(war.TodayRowCount == 9 && war.DaysRowCount == 6, "the War tab lists today's actions and the six days (" + war.TodayRowCount + " / " + war.DaysRowCount + ")");
                    check(AllText(war.Root).Any(t => t.Contains("Anvil Aide never does this")), "the War tab marks the gem action (" + mode + ")");
                    check(((TextBlock)war.Root.FindName("WarRead")).Text.StartsWith("Last read ") && ((Button)war.Root.FindName("RunWar")).IsEnabled, "the War tab shows when it was last read and has Run now (" + mode + ")");
                    // 0.3.12 (the owner): the actions card steps through the days with arrows and a button per day; it opens on today, whose button stands out
                    var chips = ((WrapPanel)war.Root.FindName("DayChips")).Children.OfType<Button>().ToList();
                    Func<string> badgeText = () => ((TextBlock)war.Root.FindName("DayBadgeText")).Text;
                    Func<string> dayInfo = () => ((TextBlock)war.Root.FindName("TodayInfo")).Text;
                    var actionsHost = (StackPanel)war.Root.FindName("TodayHost");
                    check(chips.Count == 6 && chips.Count(c => (string)c.Tag == "today") == 1 && (string)chips[1].Tag == "today" && chips[1].Content.ToString() == "Day 2 · today",
                        "six day buttons, and only day 2's says today (" + string.Join(", ", chips.Select(c => c.Content)) + ")");
                    check(war.ShownDay == 2 && badgeText() == "TODAY" && ((TextBlock)war.Root.FindName("DayTitle")).Text == "Day 2 of 6" && ((Button)war.Root.FindName("DayPrev")).IsEnabled,
                        "the actions card opens on today (day " + war.ShownDay + ", " + badgeText() + ")");
                    Click(war.Root, "DayNext"); Pump(150);
                    check(war.ShownDay == 3 && badgeText() == "TOMORROW" && war.TodayRowCount == 3 && AllText(actionsHost).Any(t => t.Contains("Hatch Common Egg")) && dayInfo().Contains("Starts in 15h"),
                        "the next-day arrow shows tomorrow's objectives and when the day starts: " + dayInfo());
                    Click(war.Root, "DayPrev"); Click(war.Root, "DayPrev"); Pump(150);
                    check(war.ShownDay == 1 && badgeText() == "WON" && dayInfo().Contains("Won by [HOLD]: 461,959 vs 0 points") && !((Button)war.Root.FindName("DayPrev")).IsEnabled,
                        "the day-before arrow goes back to day 1 (won, its result) and stops there: " + dayInfo());
                    chips = ((WrapPanel)war.Root.FindName("DayChips")).Children.OfType<Button>().ToList();
                    chips[5].RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); Pump(150);
                    check(war.ShownDay == 6 && badgeText() == "IN 4 DAYS" && AllText(actionsHost).Any(t => t == "varies") && !((Button)war.Root.FindName("DayNext")).IsEnabled,
                        "a day button jumps to that day, and the next-day arrow stops at the last day (" + badgeText() + ")");
                    chips = ((WrapPanel)war.Root.FindName("DayChips")).Children.OfType<Button>().ToList();
                    check((string)chips[1].Tag == "today" && chips[5].FontWeight == FontWeights.Bold && chips[1].FontWeight != FontWeights.Bold, "today's button keeps its mark while another day is shown");
                    chips[4].RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); Pump(150);
                    check(war.ShownDay == 5 && war.TodayRowCount == 0 && AllText(actionsHost).Any(t => t.Contains("Day 5's objectives have not been read yet")), "a day whose list was not read says so");
                    war.Shown(); Pump(150);
                    check(war.ShownDay == 2 && war.TodayRowCount == 9, "opening the tab again shows today (day " + war.ShownDay + ")");
                    var rewardsHost = (WrapPanel)war.Root.FindName("RewardsHost");
                    check(rewardsHost.Children.Count == 6 && AllText(rewardsHost).Any(t => t == "265 hammers"), "the rewards are listed (" + rewardsHost.Children.Count + ")");
                    DateTime t0 = new DateTime(2026, 11, 11, 12, 0, 0, DateTimeKind.Utc);
                    var sample = new ClanWarSnapshot { ReadUtc = t0, DayEndsUtc = t0.AddHours(15).AddMinutes(11), CollectUtc = t0.AddDays(4).AddHours(15) };
                    check(WarPage.TimeLeftText(sample, t0) == "15h 11m left" && WarPage.TimeLeftText(sample, t0.AddDays(1)) == "day over" && WarPage.TimeLeftText(new ClanWarSnapshot(), t0) == "", "War tab: time left text");
                    check(WarPage.CollectLine(sample, t0) == "Collect in 4d 15h." && WarPage.ReadLine(sample, t0.AddMinutes(5)) == "Last read 5m ago.", "War tab: collect and last-read text");
                    check(WarPage.Points(new ClanWarAction { Points = 9000 }) == "+9,000" && WarPage.Points(new ClanWarAction { Variable = true }) == "varies", "War tab: points text");
                    // 0.3.10: a reading from day 5 is not "today" once day 5 is over (live 2026-11-15: the day 6 page could not be read for 11 hours)
                    var old5 = new ClanWarSnapshot { ReadUtc = t0, InWar = true, Day = 5, DayEndsUtc = t0.AddHours(1), LastTryUtc = t0.AddHours(11), LastProblem = "The clan war page could not be read (a score was not read)." };
                    for (int d = 1; d <= 6; d++) old5.Days.Add(new ClanWarDay { Day = d, WinningPoints = d == 1 ? 1 : d == 6 ? 4 : 2, Winner = d <= 4 ? "HOLD" : "", WonByUs = d <= 4 });
                    check(WarPage.DayByClock(old5, t0.AddMinutes(30)) == 5 && WarPage.DayByClock(old5, t0.AddHours(12)) == 6 && WarPage.DayByClock(old5, t0.AddDays(3)) == 7, "War tab: day 5 read before its end is day 6 by the clock after it, and past day 6 the war is over");
                    check(WarPage.StatusLine(old5, t0.AddHours(12)).Contains("Day 6 of 6 by the clock") && WarPage.StatusLine(old5, t0.AddHours(12)).Contains("13h 00m left") && WarPage.StatusLine(old5, t0.AddHours(12)).Contains("war points 7 : 0"), "War tab: the old reading's status line follows the clock: " + WarPage.StatusLine(old5, t0.AddHours(12)));
                    string staleNote = WarPage.StaleNote(old5, t0.AddHours(12));
                    check(staleNote != null && staleNote.Contains("Day 5 ended 11h 0m ago") && staleNote.Contains("day 6 now") && staleNote.Contains("a score was not read") && WarPage.StaleNote(old5, t0.AddMinutes(30)) != null, "War tab: the note says day 5 is over and why the last try failed (a failed try is noted even before the day ends): " + staleNote);
                    old5.LastProblem = null;
                    check(WarPage.StaleNote(old5, t0.AddMinutes(30)) == null && WarPage.ReadLine(old5, t0.AddHours(12)) == "Last read 12h 0m ago.", "War tab: a current reading has no note");
                    // 0.3.12: today by the clock moves the day buttons too; a day read as over without a result says so
                    string fgKey, bgKey;
                    check(WarPage.Today(old5, t0.AddHours(12)) == 6 && WarPage.DefaultDay(old5, t0.AddHours(12)) == 6 && WarPage.DayBadge(old5, 5, t0.AddHours(12), out fgKey, out bgKey) == "OVER"
                        && WarPage.DayInfo(old5, 5, t0.AddHours(12)).Contains("its result has not been read yet") && WarPage.Today(old5, t0.AddDays(3)) == 0 && WarPage.DefaultDay(old5, t0.AddDays(3)) == 6,
                        "War tab: by the clock today is day 6, day 5 is over without a result, and past the last day there is no today and the card opens on day 6");
                    // 0.3.12 (live 2026-11-16): the Final Result
                    var ended = new ClanWarSnapshot { ReadUtc = t0, InWar = true, Ended = true, Day = 6, WonByUs = true, FinalOurs = 13, FinalTheirs = 0, TierPoints = 5, Mvp = "Vessia",
                        NextWarUtc = t0.AddHours(13).AddMinutes(1), RewardsCollected = true, Outlook = "won", OurDaysWon = 6 };
                    for (int d = 1; d <= 6; d++) ended.Days.Add(new ClanWarDay { Day = d, WinningPoints = d == 1 ? 1 : d == 6 ? 4 : 2, Winner = "HOLD", WonByUs = true, HasResult = true, ResultOurPoints = 1000 * d });
                    ended.Days[5].Actions.Add(new ClanWarAction { Name = "Win the all-out Brawl", Points = 1000 });
                    check(WarPage.StatusLine(ended, t0) == "The war is over  ·  your clan won  ·  +5 tier points  ·  next war in 13h 01m  ·  MVP Vessia" && WarPage.ScoreText(ended) == "13  :  0",
                        "War tab: the Final Result's status line and score: " + WarPage.StatusLine(ended, t0));
                    check(WarPage.Today(ended, t0) == 0 && WarPage.DefaultDay(ended, t0) == 6 && WarPage.DayCount(ended, t0) == 6 && WarPage.DayBadge(ended, 6, t0, out fgKey, out bgKey) == "WON" && fgKey == "Good"
                        && WarPage.DayInfo(ended, 6, t0).StartsWith("Won by [HOLD]: 6,000 vs 0 points.") && WarPage.TimeLeftText(ended, t0) == "",
                        "War tab: after the war there is no today, and the card opens on the last day: " + WarPage.DayInfo(ended, 6, t0));
                    string endedNote = WarPage.StaleNote(ended, t0.AddHours(14));
                    check(WarPage.CollectLine(ended, t0) == "The rewards were collected." && WarPage.RewardsLineText(ended) == "Your clan won the war, and each player got:" && WarPage.StaleNote(ended, t0.AddHours(13)) == null
                        && endedNote != null && endedNote.Contains("The next war began 59m ago") && WarPage.StatusLine(ended, t0.AddHours(14)).Contains("the next war has begun"),
                        "War tab: the rewards were collected, and once the next war has begun the note says so: " + endedNote);
                    // 0.3.14: Anvil Aide collects the war rewards itself (the owner, 2026-11-16)
                    var byUs = new ClanWarSnapshot { ReadUtc = t0, Ended = true, RewardsCollected = true, CollectedByUs = true, CollectedUtc = t0.AddMinutes(-20) };
                    var waiting = new ClanWarSnapshot { ReadUtc = t0, Ended = true, CollectReady = true, CollectProblem = "collecting is off on the Clan war card" };
                    check(WarPage.CollectLine(byUs, t0) == "Anvil Aide collected the rewards 20m ago." && WarPage.CollectLine(waiting, t0) == "The rewards are ready to collect. Anvil Aide did not collect them: collecting is off on the Clan war card."
                        && WarPage.CollectLine(new ClanWarSnapshot { CollectReady = true }, t0).Contains("The next war read collects them"),
                        "War tab: who collected the rewards, and why they still wait: " + WarPage.CollectLine(byUs, t0) + " / " + WarPage.CollectLine(waiting, t0));
                    // 0.3.10: a member whose line the last scan could not read shows the earlier scans' estimate, never a time nobody saw
                    Func<long, DateTime> fromMs = ms => t0.AddHours(-14);
                    check(ClanPage.LastActiveCell(new AnvilAide.Remote.ClanMemberRow { LastActiveText = "2h ago", LastActiveMs = 1 }, t0, fromMs) == "2h ago"
                        && ClanPage.LastActiveCell(new AnvilAide.Remote.ClanMemberRow { LastActiveMs = 1 }, t0, fromMs) == "about 14h ago (earlier scan)"
                        && ClanPage.LastActiveCell(new AnvilAide.Remote.ClanMemberRow(), t0, fromMs) == "unknown", "Clan tab: the last-active cell (as read, an earlier scan's estimate, or unknown)");

                    // 0.3.11: the daily Discord report. The Clan tab has "Post to Discord" and says when the report goes out; the Clan card on the Dashboard has its switch, webhook and hour.
                    var clanPage = w.Pages[6];
                    tabs.SelectedIndex = 6; Pump(300);
                    var postButton = (Button)clanPage.Root.FindName("PostDiscord");
                    check(postButton != null && postButton.IsEnabled && ((TextBlock)clanPage.Root.FindName("ClanInfo")).Text.Contains("Daily Discord report at 09:00"), "the Clan tab has Post to Discord and the report's schedule (" + mode + ")");
                    postButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                    Pump(200);
                    var clanCard = ((DashboardPage)w.Pages[0]).CardBody(TaskIds.Clan);
                    var clanTexts = AllText(clanCard).ToList();
                    check(FindChecks(clanCard).Any(c => LabelOf(c) == "Post a daily activity report to Discord") && clanTexts.Any(t => t == "Clan report webhook") && clanTexts.Any(t => t == "Post the report at"),
                        "the Clan card has the daily report switch, its webhook and its hour (" + mode + ")");

                    // Commands reach the host.
                    var cmd = host.Execute(RemoteCommands.SetTaskEnabled, UiContext.Args("task", "dungeons", "enabled", true));
                    check(cmd.Ok, "setTaskEnabled works on the demo host");

                    // Regression: a connection check that returns nothing must not leave the page "checking" (Restart is blocked meanwhile).
                    host.CheckOverride = () => null;
                    tabs.SelectedIndex = 10; Pump(200);
                    Click(settings.Root, "CheckConnection");
                    Pump(900);
                    check(!w.Context.CheckingConnection, "a null connection report does not leave the check marked as running (" + mode + ")");
                    check(((Button)settings.Root.FindName("CheckConnection")).IsEnabled, "Check connection is usable again after a failed check (" + mode + ")");
                    host.CheckOverride = null;

                    // Regression: the idle guard stops the engine even when nothing is busy, so no task can start between the check and the close.
                    host.Execute(RemoteCommands.Start, new Dictionary<string, object>());
                    check(host.GetStatus().Running, "the demo engine is running before the idle guard");
                    var idle = w.WaitUntilIdle("restart");
                    for (int i = 0; i < 60 && !idle.IsCompleted; i++) Pump(50);
                    check(idle.IsCompleted && idle.Result, "the idle guard passes when nothing is busy (" + mode + ")");
                    check(!host.GetStatus().Running, "the idle guard stopped the engine first (" + mode + ")");
                    check(((Button)w.Window.FindName("Restart")).IsEnabled && ((Button)w.Window.FindName("Transfer")).IsEnabled, "Restart and Export / import are enabled again after the guard (" + mode + ")");

                    // The header's Close game follows the instance state like the Dashboard's Close.
                    host.Execute(RemoteCommands.CloseInstance, new Dictionary<string, object>());
                    w.Refresh(false); Pump(50);
                    check(!((Button)w.Window.FindName("CloseGame")).IsEnabled, "Close game is off while the instance is closed (" + mode + ")");
                    host.Execute(RemoteCommands.OpenInstance, new Dictionary<string, object>());
                    w.Refresh(false); Pump(50);
                    check(((Button)w.Window.FindName("CloseGame")).IsEnabled && ((Button)w.Window.FindName("ExitApp")).IsEnabled, "Close game and Exit are usable while the instance is open (" + mode + ")");

                    w.ForceClose();
                    host.Dispose();
                }
                app.Shutdown();
            }
            catch (Exception ex)
            {
                failed++;
                write("EXCEPTION: " + ex);
            }
            write("self-test-ui: " + (failed == 0 ? "PASS" : "FAIL") + " (" + checks + " checks, " + failed + " failed)");
            return failed == 0 ? 0 : 1;
        }

        // ------------------------------------------------------------------ --demo-shots

        static string Slug(string s) { return new string(s.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray()); }

        static void Capture(Window w, string path)
        {
            var content = (FrameworkElement)w.Content;
            int width = (int)Math.Ceiling(content.ActualWidth), height = (int)Math.Ceiling(content.ActualHeight);
            var visual = new DrawingVisual();
            using (DrawingContext dc = visual.RenderOpen())
            {
                dc.DrawRectangle(w.Background, null, new Rect(0, 0, width, height));
                dc.DrawRectangle(new VisualBrush(content), null, new Rect(0, 0, width, height));
            }
            var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (var stream = File.Create(path)) encoder.Save(stream);
        }

        static IEnumerable<CheckBox> FindChecks(DependencyObject parent)
        {
            foreach (object child in LogicalTreeHelper.GetChildren(parent))
            {
                var d = child as DependencyObject;
                if (d == null) continue;
                var box = d as CheckBox;
                if (box != null) yield return box;
                foreach (CheckBox inner in FindChecks(d)) yield return inner;
            }
        }

        static string LabelOf(CheckBox box)
        {
            var panel = box.Content as StackPanel;
            var text = panel == null || panel.Children.Count == 0 ? null : panel.Children[0] as TextBlock;
            return text == null ? null : text.Text;
        }

        /// <summary>Toggles a check box the way UI Automation does (screen readers, automation tools): no mouse click event.</summary>
        static void Toggle(CheckBox box)
        {
            var provider = new CheckBoxAutomationPeer(box).GetPattern(PatternInterface.Toggle) as IToggleProvider;
            if (provider != null) provider.Toggle();
        }

        /// <summary>Every text shown under an element (text blocks and button labels).</summary>
        static List<string> AllText(DependencyObject root)
        {
            var list = new List<string>();
            Action<DependencyObject> walk = null;
            walk = d =>
            {
                var tb = d as TextBlock;
                if (tb != null && !string.IsNullOrEmpty(tb.Text)) list.Add(tb.Text);
                var btn = d as Button;
                if (btn != null && btn.Content is string) list.Add((string)btn.Content);
                foreach (object child in LogicalTreeHelper.GetChildren(d))
                {
                    var dep = child as DependencyObject;
                    if (dep != null) walk(dep);
                }
            };
            walk(root);
            return list;
        }

        static void Click(FrameworkElement scope, string name)
        {
            var button = scope.FindName(name) as Button;
            if (button == null) return;
            button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        }

        public static int Shots(string folder, int width, int height, string theme, bool firstRun, bool attention, Action<string> write)
        {
            try
            {
                string root = Path.Combine(Path.GetTempPath(), "AnvilAide-shots");
                Directory.CreateDirectory(root);
                Directory.CreateDirectory(folder);
                Paths.UseRoot(root);
                Log.Configure(Paths.Logs);
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                var host = new DemoDesktopHost(firstRun, attention ? "A screen Anvil Aide has never seen is open (Dungeon battle). It paused and will not tap. Look at the game, then press Resume." : null);
                var w = new AppWindow(host, null, true);
                w.TrayEnabled = false;
                w.Context.Prefs.Theme = theme;
                Theme.Apply(w.Window.Resources, theme);
                w.Window.Width = width; w.Window.Height = height;
                ShowOffscreen(w.Window);
                Pump(900);
                var tabs = (TabControl)w.Window.FindName("Tabs");
                string tag = width + "x" + height + "-" + theme + (firstRun ? "-first" : "") + (attention ? "-attn" : "");
                for (int i = 0; i < w.Pages.Count; i++)
                {
                    tabs.SelectedIndex = i;
                    PageBase page = w.Pages[i];
                    if (page.Title == "Gear") Pump(2600); else Pump(700);
                    // 0.5.1: the Dashboard with the Eggs card (the pet scan under it) and the Mounts card open
                    var dashboard = page as DashboardPage;
                    if (dashboard != null && !firstRun) { dashboard.OpenCard(TaskIds.Eggs); dashboard.OpenCard(TaskIds.Mounts); Pump(400); }
                    string baseName = Path.Combine(folder, (i + 1).ToString("00") + "-" + Slug(page.Title) + "-" + tag);
                    Capture(w.Window, baseName + ".png");
                    write("wrote " + baseName + ".png");

                    var scroll = (page.Root as ScrollViewer) ?? page.Root.FindName("SettingsScroll") as ScrollViewer;
                    if (scroll == null) continue;
                    int part = 2;
                    double step = Math.Max(100, scroll.ViewportHeight - 40);
                    while (scroll.VerticalOffset < scroll.ScrollableHeight - 1 && part <= 9)
                    {
                        scroll.ScrollToVerticalOffset(scroll.VerticalOffset + step);
                        Pump(250);
                        Capture(w.Window, baseName + "-p" + part + ".png");
                        write("wrote " + baseName + "-p" + part + ".png");
                        part++;
                    }
                    scroll.ScrollToVerticalOffset(0);
                    if (page.Title == "War" && !firstRun)
                    {
                        // 0.3.12: another day picked with the arrows, then the war after its last day (the Final Result)
                        Click(page.Root, "DayNext");
                        Pump(300);
                        Capture(w.Window, baseName + "-next.png");
                        write("wrote " + baseName + "-next.png");
                        host.Knowledge.ClanWar = DemoDesktopHost.BuildEndedWar(DateTime.UtcNow);
                        page.Shown();
                        Pump(400);
                        Capture(w.Window, baseName + "-ended.png");
                        write("wrote " + baseName + "-ended.png");
                        scroll.ScrollToVerticalOffset(scroll.ScrollableHeight);
                        Pump(300);
                        Capture(w.Window, baseName + "-ended-p2.png");
                        write("wrote " + baseName + "-ended-p2.png");
                        scroll.ScrollToVerticalOffset(0);
                    }
                    if (page.Title == "Settings" && !firstRun)
                    {
                        Click(page.Root, "CheckConnection");
                        Pump(4200);
                        Capture(w.Window, baseName + "-check.png");
                        write("wrote " + baseName + "-check.png");
                    }
                }
                w.ForceClose();
                host.Dispose();
                app.Shutdown();
                return 0;
            }
            catch (Exception ex)
            {
                write("EXCEPTION: " + ex);
                return 1;
            }
        }
    }
}
