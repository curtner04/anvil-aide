using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using AnvilAide.Core;
using AnvilAide.Remote;
using AnvilAide.Tasks;

namespace AnvilAide.App
{
    /// <summary>
    /// The engine's live log (polled), with copy and clear, and a filter by task (0.5.7, the owner 2026-11-27: "The log is kinda messy to look for anything. Can that
    /// have task-based filters?"): each line's topic (<see cref="LogTopics"/>) picks it in or out, and "Warnings and errors only" narrows it further.
    /// </summary>
    public sealed class LogView : PageBase
    {
        const string Xaml = """
<Grid xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
 <Grid.RowDefinitions><RowDefinition Height="Auto"/><RowDefinition Height="*"/></Grid.RowDefinitions>
 <StackPanel Margin="0,0,0,8">
  <WrapPanel>
   <TextBlock Text="Show" VerticalAlignment="Center" Margin="0,0,8,6"/>
   <ComboBox x:Name="LogFilter" MinWidth="170" Margin="0,0,16,6" VerticalAlignment="Center"/>
   <CheckBox x:Name="LogProblems" Content="Warnings and errors only" VerticalAlignment="Center" Margin="0,0,16,6"/>
   <CheckBox x:Name="FollowLog" Content="Follow newest" IsChecked="True" VerticalAlignment="Center" Margin="0,0,16,6"/>
   <TextBlock x:Name="LogCount" VerticalAlignment="Center" Style="{DynamicResource MutedText}" FontSize="12" Margin="0,0,0,6"/>
  </WrapPanel>
  <DockPanel>
   <TextBlock Text="Find" VerticalAlignment="Center" Margin="0,0,10,0"/>
   <Button DockPanel.Dock="Right" x:Name="ClearLog" Content="Clear view" Style="{DynamicResource Ghost}" Margin="8,0,0,0" ToolTip="Empties this view only; the log files are kept"/>
   <Button DockPanel.Dock="Right" x:Name="CopyLog" Content="Copy log" Margin="16,0,0,0" ToolTip="Copy the lines shown to the clipboard"/>
   <Button DockPanel.Dock="Right" x:Name="ResetLog" Content="Reset filters" Style="{DynamicResource Ghost}" Margin="8,0,0,0"/>
   <TextBox x:Name="LogSearch" AutomationProperties.Name="Find in log messages" ToolTip="Find text in recent messages. Press Esc to clear the search."/>
  </DockPanel>
 </StackPanel>
 <Border Grid.Row="1" Style="{DynamicResource CardBorder}" Padding="10,8" Margin="0">
  <ListBox x:Name="LogList" FontFamily="Consolas" FontSize="12.5" VirtualizingStackPanel.IsVirtualizing="True"/>
 </Border>
</Grid>
""";

        /// <summary>Lines kept in memory (every topic), and the most shown at once.</summary>
        internal const int MaxKept = 6000, MaxLines = 1500;
        const string AllTopics = "";

        internal sealed class Entry
        {
            public DateTime Time; public string Level, Message, Topic;
            public string Text { get { return Time.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + " " + Level.PadRight(5) + " " + Message; } }
            public bool Problem { get { return Level.StartsWith("ERR", StringComparison.Ordinal) || Level.StartsWith("WARN", StringComparison.Ordinal); } }
        }

        readonly List<Entry> entries = new List<Entry>();
        readonly List<string> lines = new List<string>();   // the lines shown, for Copy log
        long lastId;
        bool follow = true;
        string topic = AllTopics;
        bool problemsOnly, resetting;
        string query = "";
        int matches;

        /// <summary>True when <paramref name="e"/> passes the filter (<paramref name="topicFilter"/> "" is every topic).</summary>
        internal static bool Shows(Entry e, string topicFilter, bool problems, string find)
        {
            if (problems && !e.Problem) return false;
            return (string.IsNullOrEmpty(topicFilter) || e.Topic == topicFilter)
                && (find.Length == 0 || e.Message.IndexOf(find, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        public LogView(UiContext ctx) : base(ctx)
        {
            Root = Ui.Load(Xaml);
            Get<Button>("CopyLog").Click += (s, e) =>
            {
                if (Ui.CopyText(string.Join(Environment.NewLine, lines)))
                    Ctx.SetStatus("Copied " + lines.Count + " log lines.");
                else Ctx.SetStatus("Clipboard busy. Try Copy log again.", true);
            };
            Get<Button>("ClearLog").Click += (s, e) => { entries.Clear(); Rebuild(); };
            var search = Get<TextBox>("LogSearch");
            search.TextChanged += (s, e) => { query = search.Text.Trim(); Rebuild(); };
            search.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == System.Windows.Input.Key.Escape) { search.Clear(); e.Handled = true; }
            };
            var filter = Get<ComboBox>("LogFilter");
            filter.Items.Add(new ComboBoxItem { Content = "Everything", Tag = AllTopics });
            foreach (string t in LogTopics.All()) filter.Items.Add(new ComboBoxItem { Content = LogTopics.DisplayName(t), Tag = t });
            filter.SelectedIndex = 0;
            filter.SelectionChanged += (s, e) => { var item = filter.SelectedItem as ComboBoxItem; topic = item == null ? AllTopics : (string)item.Tag; Rebuild(); };
            RoutedEventHandler problemsChanged = (s, e) => { problemsOnly = Get<CheckBox>("LogProblems").IsChecked == true; Rebuild(); };
            Get<CheckBox>("LogProblems").Checked += problemsChanged;
            Get<CheckBox>("LogProblems").Unchecked += problemsChanged;
            Get<Button>("ResetLog").Click += (s, e) =>
            {
                resetting = true;
                try { filter.SelectedIndex = 0; Get<CheckBox>("LogProblems").IsChecked = false; search.Clear(); }
                finally { resetting = false; }
                Rebuild();
            };
            UpdateCount();
            RoutedEventHandler followChanged = (s, e) => { follow = Get<CheckBox>("FollowLog").IsChecked == true; ScrollEnd(); };
            Get<CheckBox>("FollowLog").Checked += followChanged;
            Get<CheckBox>("FollowLog").Unchecked += followChanged;
        }

        public override string Title { get { return "Log"; } }
        public override string[] RequiredNames { get { return new[] { "LogFilter", "LogSearch", "ResetLog", "LogProblems", "CopyLog", "ClearLog", "FollowLog", "LogList", "LogCount" }; } }

        public override void Tick() { Reload(); }

        public override void Reload()
        {
            if (!Ctx.HasHost) return;
            try
            {
                var page = Ctx.Host.GetLog(lastId);
                if (page != null && page.LastId < lastId) { AddEntries(page); page = Ctx.Host.GetLog(0); }
                AddEntries(page);
            }
            catch (Exception ex) { Log.Warn("Log read failed: " + ex.Message); }
        }

        internal void AddEntries(LogPage page)
        {
            if (page == null) return;
            if (page.LastId < lastId) { entries.Clear(); Rebuild(); }
            lastId = page.LastId;
            if (page.Entries == null || page.Entries.Count == 0) return;
            var list = Get<ListBox>("LogList");
            foreach (LogLine line in page.Entries)
            {
                var e = new Entry
                {
                    Time = Epoch.ToUtc(line.TimeMs).ToLocalTime(), Level = (line.Level ?? "Info").ToUpperInvariant(), Message = line.Message ?? "",
                    Topic = line.Topic ?? LogTopics.Of(line.Message, null)
                };
                entries.Add(e);
                if (!Shows(e, topic, problemsOnly, query)) continue;
                matches++;
                lines.Add(e.Text);
                list.Items.Add(Render(e));
            }
            int expired = entries.Count - MaxKept;
            if (expired > 0)
            {
                for (int i = 0; i < expired; i++)
                    if (Shows(entries[i], topic, problemsOnly, query)) matches--;
                entries.RemoveRange(0, expired);
            }
            while (list.Items.Count > Math.Min(matches, MaxLines)) { list.Items.RemoveAt(0); lines.RemoveAt(0); }
            UpdateCount();
            ScrollEnd();
        }

        /// <summary>Shows the kept lines again through the current filter (the newest MaxLines of them).</summary>
        void Rebuild()
        {
            if (resetting) return;
            var list = Get<ListBox>("LogList");
            list.Items.Clear(); lines.Clear();
            List<Entry> shown = entries.Where(x => Shows(x, topic, problemsOnly, query)).ToList();
            matches = shown.Count;
            foreach (Entry e in shown.Skip(Math.Max(0, shown.Count - MaxLines))) { lines.Add(e.Text); list.Items.Add(Render(e)); }
            UpdateCount();
            ScrollEnd();
        }

        static TextBlock Render(Entry e)
        {
            string key = e.Level.StartsWith("ERR", StringComparison.Ordinal) ? "Bad" : e.Level.StartsWith("WARN", StringComparison.Ordinal) ? "Warn" : "Text";
            var text = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 1) };
            var timeRun = new System.Windows.Documents.Run(e.Time.ToString("HH:mm:ss", CultureInfo.InvariantCulture) + "  ");
            timeRun.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "Muted");
            var levelRun = new System.Windows.Documents.Run((e.Level.Length > 4 ? e.Level.Substring(0, 4) : e.Level).PadRight(4) + "  ");
            levelRun.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, key == "Text" ? "Muted" : key);
            var message = new System.Windows.Documents.Run(e.Message);
            message.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, key);
            text.Inlines.Add(timeRun); text.Inlines.Add(levelRun); text.Inlines.Add(message);
            return text;
        }

        void UpdateCount()
        {
            bool filtered = topic != AllTopics || problemsOnly || query.Length > 0;
            Txt("LogCount").Text = (matches > lines.Count ? "Newest " + lines.Count + " of " : "")
                + (filtered ? matches + (matches == 1 ? " match" : " matches") + " / " + entries.Count + " lines" : entries.Count + (entries.Count == 1 ? " line" : " lines"));
            Get<Button>("ResetLog").IsEnabled = filtered;
            Get<Button>("CopyLog").IsEnabled = lines.Count > 0;
            Get<Button>("ClearLog").IsEnabled = entries.Count > 0;
        }

        void ScrollEnd()
        {
            if (!follow) return;
            var list = Get<ListBox>("LogList");
            if (list.Items.Count > 0) list.ScrollIntoView(list.Items[list.Items.Count - 1]);
        }
    }
}
