using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using AnvilAide.Core;
using AnvilAide.Remote;

namespace AnvilAide.App
{
    /// <summary>The engine's live log (polled), with copy and clear.</summary>
    public sealed class LogView : PageBase
    {
        const string Xaml = """
<Grid xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
 <Grid.RowDefinitions><RowDefinition Height="Auto"/><RowDefinition Height="*"/></Grid.RowDefinitions>
 <Grid Margin="0,0,0,10">
  <Grid.ColumnDefinitions><ColumnDefinition Width="Auto"/><ColumnDefinition Width="Auto"/><ColumnDefinition Width="Auto"/><ColumnDefinition Width="*"/></Grid.ColumnDefinitions>
  <Button x:Name="CopyLog" Content="Copy log" Margin="0,0,8,0" ToolTip="Copy every line shown to the clipboard"/>
  <Button x:Name="ClearLog" Grid.Column="1" Content="Clear view" Style="{DynamicResource Ghost}" Margin="0,0,16,0" ToolTip="Empties this view only; the log files are kept"/>
  <CheckBox x:Name="FollowLog" Grid.Column="2" Content="Follow newest" IsChecked="True" VerticalAlignment="Center"/>
  <TextBlock x:Name="LogCount" Grid.Column="3" HorizontalAlignment="Right" VerticalAlignment="Center" Style="{DynamicResource MutedText}" FontSize="12"/>
 </Grid>
 <Border Grid.Row="1" Style="{DynamicResource CardBorder}" Padding="10,8" Margin="0">
  <ListBox x:Name="LogList" FontFamily="Consolas" FontSize="12.5" VirtualizingStackPanel.IsVirtualizing="True"/>
 </Border>
</Grid>
""";

        const int MaxLines = 1500;
        readonly List<string> lines = new List<string>();
        long lastId;
        bool follow = true;

        public LogView(UiContext ctx) : base(ctx)
        {
            Root = Ui.Load(Xaml);
            Get<Button>("CopyLog").Click += (s, e) =>
            {
                Ui.CopyText(string.Join(Environment.NewLine, lines));
                Ctx.SetStatus("Copied " + lines.Count + " log lines.");
            };
            Get<Button>("ClearLog").Click += (s, e) => { Get<ListBox>("LogList").Items.Clear(); lines.Clear(); UpdateCount(); };
            RoutedEventHandler followChanged = (s, e) => { follow = Get<CheckBox>("FollowLog").IsChecked == true; ScrollEnd(); };
            Get<CheckBox>("FollowLog").Checked += followChanged;
            Get<CheckBox>("FollowLog").Unchecked += followChanged;
        }

        public override string Title { get { return "Log"; } }
        public override string[] RequiredNames { get { return new[] { "CopyLog", "ClearLog", "FollowLog", "LogList", "LogCount" }; } }

        public override void Tick() { Reload(); }

        public override void Reload()
        {
            if (!Ctx.HasHost) return;
            try { AddEntries(Ctx.Host.GetLog(lastId)); }
            catch (Exception ex) { Log.Warn("Log read failed: " + ex.Message); }
        }

        void AddEntries(LogPage page)
        {
            if (page == null) return;
            if (page.LastId < lastId) { Get<ListBox>("LogList").Items.Clear(); lines.Clear(); }   // the engine restarted its counter
            lastId = page.LastId;
            if (page.Entries == null || page.Entries.Count == 0) return;
            var list = Get<ListBox>("LogList");
            foreach (LogLine entry in page.Entries)
            {
                DateTime t = Epoch.ToUtc(entry.TimeMs).ToLocalTime();
                string time = t.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
                string level = (entry.Level ?? "Info").ToUpperInvariant();
                string key = level.StartsWith("ERR") ? "Bad" : level.StartsWith("WARN") ? "Warn" : "Text";
                lines.Add(t.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + " " + level.PadRight(5) + " " + entry.Message);

                var text = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 1) };
                var timeRun = new System.Windows.Documents.Run(time + "  ");
                timeRun.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "Muted");
                var levelRun = new System.Windows.Documents.Run((level.Length > 4 ? level.Substring(0, 4) : level).PadRight(4) + "  ");
                levelRun.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, key == "Text" ? "Muted" : key);
                var message = new System.Windows.Documents.Run(entry.Message ?? "");
                message.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, key);
                text.Inlines.Add(timeRun); text.Inlines.Add(levelRun); text.Inlines.Add(message);
                list.Items.Add(text);
            }
            while (list.Items.Count > MaxLines) { list.Items.RemoveAt(0); lines.RemoveAt(0); }
            UpdateCount();
            ScrollEnd();
        }

        void UpdateCount()
        {
            Txt("LogCount").Text = lines.Count + " line" + (lines.Count == 1 ? "" : "s");
        }

        void ScrollEnd()
        {
            if (!follow) return;
            var list = Get<ListBox>("LogList");
            if (list.Items.Count > 0) list.ScrollIntoView(list.Items[list.Items.Count - 1]);
        }
    }
}
