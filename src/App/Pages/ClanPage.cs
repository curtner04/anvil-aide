using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using AnvilAide.Core;
using AnvilAide.Remote;
using AnvilAide.Tasks;
using Microsoft.Win32;

namespace AnvilAide.App
{
    /// <summary>The clan member list with last-active times, an inactive-only filter and a CSV export.</summary>
    public sealed class ClanPage : PageBase
    {
        const string Xaml = """
<ScrollViewer xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" VerticalScrollBarVisibility="Auto" Padding="0,0,8,0">
 <StackPanel>
  <Border x:Name="ClanNote" Style="{DynamicResource NoteBorder}" Visibility="Collapsed" Margin="0,0,0,12"><TextBlock x:Name="ClanNoteText" TextWrapping="Wrap" Foreground="{DynamicResource Warn}"/></Border>
  <Border Style="{DynamicResource CardBorder}">
   <StackPanel>
    <Grid>
     <Grid.ColumnDefinitions><ColumnDefinition Width="*"/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions>
     <StackPanel>
      <TextBlock Text="CLAN MEMBERS" Style="{DynamicResource Cap}"/>
      <TextBlock x:Name="ClanTitle" Style="{DynamicResource H2}"/>
      <TextBlock x:Name="ClanInfo" Style="{DynamicResource MutedText}" FontSize="12" Margin="0,2,0,10"/>
     </StackPanel>
     <StackPanel Grid.Column="1" Orientation="Horizontal" VerticalAlignment="Top">
      <Button x:Name="ScanClan" Content="Scan now" Margin="0,0,8,0" ToolTip="Read the member list now (read only)"/>
      <Button x:Name="PostDiscord" Content="Post to Discord" Style="{DynamicResource Ghost}" Margin="0,0,8,0" ToolTip="Post this activity report to the clan's Discord channel now (the webhook is set on the Dashboard's Clan card)"/>
      <Button x:Name="ExportCsv" Content="Export CSV..." Style="{DynamicResource Ghost}"/>
     </StackPanel>
    </Grid>
    <CheckBox x:Name="InactiveOnly" Content="Show inactive members only" Margin="0,0,0,10"/>
    <StackPanel x:Name="MemberHost"/>
    <TextBlock x:Name="ClanFoot" Style="{DynamicResource MutedText}" FontSize="12" Margin="0,10,0,0"/>
   </StackPanel>
  </Border>
 </StackPanel>
</ScrollViewer>
""";

        readonly Table table;
        ClanReport report;
        string signature;

        public ClanPage(UiContext ctx) : base(ctx)
        {
            Root = Ui.Load(Xaml);
            table = new Table(new TableCol("Member"), new TableCol("Role", 110), new TableCol("Power", 80, true), new TableCol("Last active", 120), new TableCol("Status", 130));
            Get<StackPanel>("MemberHost").Children.Add(table.Panel);
            RoutedEventHandler onlyChanged = (s, e) => { signature = null; Render(); };   // Checked/Unchecked: mouse, keyboard and UI Automation
            Get<CheckBox>("InactiveOnly").Checked += onlyChanged;
            Get<CheckBox>("InactiveOnly").Unchecked += onlyChanged;
            Get<Button>("ExportCsv").Click += (s, e) => ExportCsv();
            Get<Button>("PostDiscord").Click += (s, e) => PostDiscord();
            Get<Button>("ScanClan").Click += (s, e) => Ctx.Run(RemoteCommands.RunNow, UiContext.Args("task", TaskIds.Clan));
        }

        public override string Title { get { return "Clan"; } }
        public override string[] RequiredNames { get { return new[] { "ClanTitle", "ClanInfo", "InactiveOnly", "ExportCsv", "PostDiscord", "MemberHost", "ClanNote" }; } }

        public override void Reload()
        {
            if (!Ctx.HasHost) return;
            report = Ctx.Host.GetClan();
            Render();
        }

        void Render()
        {
            if (report == null || !report.Available || report.Members == null || report.Members.Count == 0)
            {
                Get<Border>("ClanNote").Visibility = Visibility.Visible;
                Txt("ClanNoteText").Text = string.IsNullOrEmpty(report == null ? null : report.Note)
                    ? "No clan data yet. Either you are not in a clan, or the member list has not been scanned. Switch on Clan activity on the Dashboard, then press Scan now (Anvil Aide only reads the list)."
                    : report.Note;
                Txt("ClanTitle").Text = "No members scanned";
                Txt("ClanInfo").Text = "";
                Txt("ClanFoot").Text = "";
                Get<Button>("ExportCsv").IsEnabled = false;
                Get<Button>("PostDiscord").IsEnabled = false;
                if (signature != "none") { signature = "none"; table.Clear(); table.SetEmpty("Nothing to show yet."); }
                return;
            }
            Get<Border>("ClanNote").Visibility = Visibility.Collapsed;
            Get<Button>("ExportCsv").IsEnabled = true;
            bool only = Get<CheckBox>("InactiveOnly").IsChecked == true;
            int inactive = report.Members.Count(m => m.Inactive);
            Txt("ClanTitle").Text = (string.IsNullOrEmpty(report.ClanName) ? "Your clan" : report.ClanName) + "  ·  " + report.Members.Count + " members, " + inactive + " inactive";
            Txt("ClanInfo").Text = (report.ScannedMs.HasValue ? "Scanned " + Fmt.Ago(Ctx.ToUtc(report.ScannedMs.Value), Ctx.NowUtc) + ". " : "") +
                "Inactive means no activity for " + Fmt.Number(report.InactiveThresholdDays, 1) + " days or more (set on the Dashboard's Clan card)." +
                (string.IsNullOrEmpty(report.ReportStatus) ? "" : Environment.NewLine + report.ReportStatus);
            Get<Button>("PostDiscord").IsEnabled = report.ReportReady;

            // a member shown with an earlier scan's estimate ("about 3h ago") is redrawn as the clock moves on (every 10 minutes is close enough)
            long estimateBucket = report.Members.Any(m => string.IsNullOrEmpty(m.LastActiveText) && m.LastActiveMs.HasValue) ? Ctx.NowUtc.Ticks / TimeSpan.FromMinutes(10).Ticks : 0;
            string sig = only + ":" + (report.ScannedMs ?? 0) + ":" + estimateBucket + ":" + report.Members.Count + ":" + string.Join(",", report.Members.Select(m => m.Name + m.LastActiveText));
            if (sig == signature) return;
            signature = sig;
            table.Clear();
            var members = report.Members.Where(m => !only || m.Inactive)
                .OrderByDescending(m => m.InactiveDays ?? -1).ThenBy(m => m.Name, StringComparer.OrdinalIgnoreCase).ToList();
            foreach (ClanMemberRow m in members)
            {
                string status, key;
                if (m.Inactive) { status = "Inactive " + (m.InactiveDays.HasValue ? Fmt.Number(m.InactiveDays.Value, 1) + " d" : ""); key = "Bad"; }
                else if (!m.InactiveDays.HasValue) { status = "Unknown"; key = "Muted"; }
                else { status = "Active"; key = "Good"; }
                table.Add(m.Inactive ? "BadBg" : null, Cell.Of(m.Name, null, false, m.Name), Cell.Of(m.Role ?? "", "Muted"), Cell.Of(Fmt.Amount(m.Power), "Muted"),
                    Cell.Of(LastActiveCell(m, Ctx.NowUtc, Ctx.ToUtc)), Cell.Of(status, key, m.Inactive));
            }
            table.SetEmpty(only ? "Nobody is inactive. Everyone was active within " + Fmt.Number(report.InactiveThresholdDays, 1) + " days." : "No members.");
            Txt("ClanFoot").Text = "Sorted by time since last activity, longest first. \"Last active\" is what the game showed at the scan; the status uses the best estimate over all scans.";
        }

        /// <summary>
        /// What the game showed at the last scan ("2h ago", "Online"). When that scan could not read a member's line but an earlier one did, the
        /// best estimate from the earlier scans ("about 14h ago, earlier scan") instead of "unknown" (live 2026-11-15: QuickArrow showed "unknown").
        /// </summary>
        public static string LastActiveCell(ClanMemberRow m, DateTime nowUtc, Func<long, DateTime> toUtc)
        {
            if (m == null) return "";
            if (!string.IsNullOrEmpty(m.LastActiveText)) return m.LastActiveText;
            if (!m.LastActiveMs.HasValue || toUtc == null) return "unknown";
            TimeSpan ago = nowUtc - toUtc(m.LastActiveMs.Value);
            if (ago < TimeSpan.Zero) ago = TimeSpan.Zero;
            string text = ago.TotalMinutes < 60 ? (int)ago.TotalMinutes + "m" : ago.TotalHours < 48 ? (int)ago.TotalHours + "h" : (int)ago.TotalDays + "d";
            return "about " + text + " ago (earlier scan)";
        }

        /// <summary>Posts the table to the clan's Discord channel now (the engine sends it in the background; the status bar says how it went).</summary>
        void PostDiscord()
        {
            if (!Ctx.HasHost) return;
            CommandResult r;
            try { r = Ctx.Host.PostClanReport(); }
            catch (Exception ex) { r = CommandResult.Fail(ex.Message); }
            Ctx.SetStatus(r == null ? "No answer from the engine." : r.Message ?? (r.Ok ? "Done." : "Not done."), r == null || !r.Ok);
        }

        // ------------------------------------------------------------------ CSV

        static string Csv(string value)
        {
            string s = value ?? "";
            // Spreadsheet formula injection: a member named "=cmd..." must not run when the file is opened.
            if (s.Length > 0 && (s[0] == '=' || s[0] == '+' || s[0] == '-' || s[0] == '@' || s[0] == '\t' || s[0] == '\r')) s = "'" + s;
            if (s.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0) s = "\"" + s.Replace("\"", "\"\"") + "\"";
            return s;
        }

        public static string BuildCsv(ClanReport r, bool inactiveOnly)
        {
            var sb = new StringBuilder();
            sb.AppendLine("Name,Role,Power,Last active,Days inactive,Inactive,Scanned (UTC)");
            string scanned = r.ScannedMs.HasValue ? Epoch.ToUtc(r.ScannedMs.Value).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) : "";
            foreach (ClanMemberRow m in r.Members.Where(m => !inactiveOnly || m.Inactive))
                sb.AppendLine(string.Join(",", new[]
                {
                    Csv(m.Name), Csv(m.Role), Math.Round(m.Power).ToString(CultureInfo.InvariantCulture), Csv(m.LastActiveText),
                    m.InactiveDays.HasValue ? m.InactiveDays.Value.ToString("0.0", CultureInfo.InvariantCulture) : "", m.Inactive ? "yes" : "no", scanned
                }));
            return sb.ToString();
        }

        void ExportCsv()
        {
            if (report == null || !report.Available) return;
            var dialog = new SaveFileDialog
            {
                Title = "Export clan members", Filter = "CSV file (*.csv)|*.csv", DefaultExt = ".csv", AddExtension = true,
                FileName = "clan-members-" + DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".csv"
            };
            if (dialog.ShowDialog(Ctx.Window) != true) return;
            try
            {
                // UTF-8 with a byte order mark so Excel reads member names with accents correctly.
                File.WriteAllText(dialog.FileName, BuildCsv(report, Get<CheckBox>("InactiveOnly").IsChecked == true), new UTF8Encoding(true));
                Ctx.SetStatus("Exported " + Path.GetFileName(dialog.FileName) + ".");
            }
            catch (Exception ex)
            {
                Log.Error("CSV export failed", ex);
                Ctx.SetStatus("Could not write the file: " + ex.Message, true);
            }
        }
    }
}
