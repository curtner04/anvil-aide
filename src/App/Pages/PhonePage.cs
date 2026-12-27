using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using AnvilAide.Core;
using AnvilAide.Remote;

namespace AnvilAide.App
{
    /// <summary>Phone access: on/off, port, pairing PIN, LAN addresses and paired devices.</summary>
    public sealed class PhonePage : PageBase
    {
        const string Xaml = """
<ScrollViewer xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" VerticalScrollBarVisibility="Auto" Padding="0,0,8,0">
 <StackPanel>
  <Border Style="{DynamicResource CardBorder}">
   <StackPanel>
    <TextBlock Text="PHONE ACCESS" Style="{DynamicResource Cap}"/>
    <Grid>
     <Grid.ColumnDefinitions><ColumnDefinition Width="*"/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions>
     <CheckBox x:Name="PhoneEnabled" Style="{DynamicResource Switch}" Content="Let my phone connect to Anvil Aide" FontWeight="SemiBold"/>
     <Border x:Name="PhonePill" Grid.Column="1" CornerRadius="11" Padding="10,2"><TextBlock x:Name="PhoneState" FontSize="12" FontWeight="SemiBold"/></Border>
    </Grid>
    <TextBlock Style="{DynamicResource MutedText}" Margin="0,8,0,0" Text="Phone access is off until you turn it on. When on, Anvil Aide serves a small web page on your home network that shows the same status and buttons as this window. You pair each phone once with a PIN."/>
    <CheckBox x:Name="PhoneStartsApp" Style="{DynamicResource Switch}" Margin="0,12,0,0" Content="Let my phone start Anvil Aide when it's closed" ToolTip="A small helper starts with Windows and waits while Anvil Aide is closed. The phone page then has buttons to start Anvil Aide, with or without the game. Nothing starts until you press one."/>
    <TextBlock x:Name="PhoneError" Foreground="{DynamicResource Bad}" TextWrapping="Wrap" Margin="0,8,0,0" Visibility="Collapsed"/>
    <StackPanel Orientation="Horizontal" Margin="0,12,0,0">
     <TextBlock Text="Port" VerticalAlignment="Center" Style="{DynamicResource MutedText}" Margin="0,0,10,0"/>
     <TextBox x:Name="PortBox" Width="90" MaxLength="5"/>
     <Button x:Name="ApplyPort" Content="Save port" Margin="10,0,0,0"/>
     <TextBlock x:Name="PortNote" Style="{DynamicResource MutedText}" FontSize="12" VerticalAlignment="Center" Margin="12,0,0,0"/>
    </StackPanel>
    <Border Style="{DynamicResource NoteBorder}" Margin="0,14,0,0">
     <StackPanel>
      <TextBlock TextWrapping="Wrap" Foreground="{DynamicResource Warn}" Text="Windows Firewall will ask the first time phone access turns on. Allow Private networks only, so the page stays on your home Wi-Fi."/>
      <TextBlock TextWrapping="Wrap" Foreground="{DynamicResource Warn}" Margin="0,4,0,0" Text="Home network only: the page is not reachable from the internet. Away from home, use a private network such as Tailscale rather than opening a port on your router."/>
     </StackPanel>
    </Border>
   </StackPanel>
  </Border>

  <Border Style="{DynamicResource CardBorder}">
   <StackPanel>
    <TextBlock Text="PAIR A PHONE" Style="{DynamicResource Cap}"/>
    <Grid>
     <Grid.ColumnDefinitions><ColumnDefinition Width="Auto"/><ColumnDefinition Width="*"/></Grid.ColumnDefinitions>
     <StackPanel VerticalAlignment="Center">
      <Button x:Name="CreatePin" Content="Create PIN" Style="{DynamicResource Primary}" MinWidth="120" Padding="14,9"/>
     </StackPanel>
     <StackPanel Grid.Column="1" Margin="22,0,0,0" VerticalAlignment="Center">
      <TextBlock x:Name="PinDigits" FontFamily="Consolas" FontSize="46" FontWeight="Bold" Foreground="{DynamicResource AccentText}"/>
      <TextBlock x:Name="PinInfo" Style="{DynamicResource MutedText}" FontSize="12"/>
     </StackPanel>
    </Grid>
    <TextBlock x:Name="PairSteps" Style="{DynamicResource MutedText}" Margin="0,10,0,6" Text="On your phone, open the first address and type the PIN. A Tailscale address needs Tailscale switched on on the phone. Each address pairs separately, so keep using the same one. A PIN works once and expires after 5 minutes."/>
    <StackPanel x:Name="UrlList"/>
   </StackPanel>
  </Border>

  <Border Style="{DynamicResource CardBorder}">
   <StackPanel>
    <Grid>
     <Grid.ColumnDefinitions><ColumnDefinition Width="*"/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions>
     <TextBlock Text="PAIRED PHONES" Style="{DynamicResource Cap}"/>
     <Button x:Name="RevokeAll" Grid.Column="1" Content="Revoke all" Style="{DynamicResource Danger}"/>
    </Grid>
    <StackPanel x:Name="DeviceHost"/>
   </StackPanel>
  </Border>
 </StackPanel>
</ScrollViewer>
""";

        readonly Table devices;
        PinInfo pin;
        string deviceSignature;
        bool loading;

        public PhonePage(UiContext ctx) : base(ctx)
        {
            Root = Ui.Load(Xaml);
            devices = new Table(new TableCol("Phone"), new TableCol("Paired", 130), new TableCol("Last seen", 120), new TableCol("Address", 120), new TableCol("", 82));
            Get<StackPanel>("DeviceHost").Children.Add(devices.Panel);

            RoutedEventHandler phoneChanged = (s, e) => { if (!loading) SetEnabled(Get<CheckBox>("PhoneEnabled").IsChecked == true); };
            Get<CheckBox>("PhoneEnabled").Checked += phoneChanged;
            Get<CheckBox>("PhoneEnabled").Unchecked += phoneChanged;
            RoutedEventHandler startsChanged = (s, e) => { if (!loading) SetStartsApp(Get<CheckBox>("PhoneStartsApp").IsChecked == true); };
            Get<CheckBox>("PhoneStartsApp").Checked += startsChanged;
            Get<CheckBox>("PhoneStartsApp").Unchecked += startsChanged;
            Get<Button>("ApplyPort").Click += (s, e) => SavePort();
            Get<Button>("CreatePin").Click += (s, e) => MakePin();
            Get<Button>("RevokeAll").Click += (s, e) =>
            {
                if (MessageBox.Show(Ctx.Window, "Sign out every paired phone? Each one has to pair again with a new PIN.", "Revoke all phones", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK) return;
                int n = Ctx.Host.Remote.Tokens.RevokeAll();
                Ctx.SetStatus(n == 0 ? "No phones were paired." : "Signed out " + n + " phone" + (n == 1 ? "" : "s") + ".");
                deviceSignature = null; Reload();
            };
        }

        public override string Title { get { return "Phone"; } }
        public override string[] RequiredNames { get { return new[] { "PhoneEnabled", "PhoneStartsApp", "PhoneState", "PortBox", "CreatePin", "PinDigits", "UrlList", "DeviceHost", "RevokeAll" }; } }

        bool lastRunning;

        RemoteOptions Options() { return RemoteOptions.Load(); }

        void SetEnabled(bool on)
        {
            RemoteService remote = Ctx.Host.Remote;
            try
            {
                RemoteOptions o = Options();
                o.Enabled = on;
                o.Save();
                if (!Ctx.IsDemo) Standby.SyncStartup(o);
                if (on)
                {
                    if (!remote.IsRunning) remote.SetPort(o.Port);   // a port saved while access was off applies now
                    if (!remote.Start())
                    {
                        Ctx.SetStatus(remote.LastError ?? "Phone access could not start.", true);
                    }
                    else Ctx.SetStatus("Phone access is on, port " + remote.Port + ".");
                }
                else
                {
                    remote.Pairing.CancelPin();
                    pin = null;
                    remote.Stop();
                    Ctx.SetStatus("Phone access is off.");
                }
            }
            catch (Exception ex)
            {
                Log.Error("Phone access toggle failed", ex);
                Ctx.SetStatus(ex.Message, true);
            }
            Reload();
        }

        void SetStartsApp(bool on)
        {
            try
            {
                RemoteOptions o = Options();
                o.PhoneStartsApp = on;
                o.Save();
                if (!Ctx.IsDemo) Standby.SyncStartup(o);
                Ctx.SetStatus(on ? "Your phone can start Anvil Aide when it is closed." : "Your phone can no longer start Anvil Aide.");
            }
            catch (Exception ex)
            {
                Log.Error("Saving the phone start switch failed", ex);
                Ctx.SetStatus(ex.Message, true);
            }
            Reload();
        }

        void SavePort()
        {
            int port;
            if (!int.TryParse(Get<TextBox>("PortBox").Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out port) || port < 1024 || port > 65535)
            {
                Ctx.SetStatus("Pick a port between 1024 and 65535 (default 8765).", true);
                return;
            }
            try
            {
                RemoteOptions o = Options();
                o.Port = port;
                o.Save();
                RemoteService remote = Ctx.Host.Remote;
                bool wasWaiting = remote.IsWaiting;
                if (!remote.IsRunning) remote.SetPort(port);   // a port change ends the wait for the old port
                if (wasWaiting && o.Enabled) remote.Start();
                if (remote.IsRunning && remote.Port != port) { Txt("PortNote").Text = "Saved. Restart Anvil Aide to listen on port " + port + "."; Ctx.SetStatus("Port saved; it applies after a restart."); }
                else { Txt("PortNote").Text = "Saved."; Ctx.SetStatus("Port saved."); }
            }
            catch (Exception ex) { Ctx.SetStatus(ex.Message, true); }
        }

        void MakePin()
        {
            RemoteService remote = Ctx.Host.Remote;
            if (!remote.IsRunning)
            {
                Ctx.SetStatus("Turn phone access on first; a phone can only pair while it is on.", true);
                return;
            }
            pin = remote.CreatePin();
            ShowPin();
        }

        void ShowPin()
        {
            var digits = Txt("PinDigits");
            var info = Txt("PinInfo");
            if (pin == null) { digits.Text = "••• •••"; Ui.Ref(digits, TextBlock.ForegroundProperty, "Muted"); info.Text = "No PIN yet. Press Create PIN."; return; }
            TimeSpan left = pin.ExpiresUtc - Ctx.NowUtc;
            string p = pin.Pin ?? "";
            if (left <= TimeSpan.Zero)
            {
                digits.Text = p.Length == 6 ? p.Substring(0, 3) + " " + p.Substring(3) : p;
                Ui.Ref(digits, TextBlock.ForegroundProperty, "Muted");
                info.Text = "Expired. Create a new PIN.";
                return;
            }
            digits.Text = p.Length == 6 ? p.Substring(0, 3) + " " + p.Substring(3) : p;
            Ui.Ref(digits, TextBlock.ForegroundProperty, "AccentText");
            info.Text = "Valid for " + ((int)left.TotalMinutes) + ":" + left.Seconds.ToString("00", CultureInfo.InvariantCulture) + ", works once.";
        }

        public override void Tick()
        {
            if (Ctx.HasHost)
            {
                RemoteService remote = Ctx.Host.Remote;
                bool running = remote.IsRunning;
                if (running != lastRunning) { lastRunning = running; Reload(); }   // a background retry may have bound the port
                else ShowState(remote);
            }
            ShowPin();
        }

        public override void Reload()
        {
            if (!Ctx.HasHost) return;
            RemoteService remote = Ctx.Host.Remote;
            RemoteOptions o = Options();
            loading = true;
            try
            {
                Get<CheckBox>("PhoneEnabled").IsChecked = remote.IsRunning || o.Enabled;
                Get<CheckBox>("PhoneStartsApp").IsChecked = o.PhoneStartsApp;
            }
            finally { loading = false; }
            var box = Get<TextBox>("PortBox");
            if (!box.IsKeyboardFocused) box.Text = (remote.IsRunning ? remote.Port : o.Port).ToString(CultureInfo.InvariantCulture);

            ShowState(remote);

            Get<Button>("CreatePin").IsEnabled = remote.IsRunning;
            RebuildUrls(remote);
            RebuildDevices(remote);
            ShowPin();
        }

        void ShowState(RemoteService remote)
        {
            var pill = Get<Border>("PhonePill");
            var state = Txt("PhoneState");
            string text, bg, fg;
            if (remote.IsRunning) { text = "Listening on port " + remote.Port; bg = "GoodBg"; fg = "Good"; }
            else if (remote.IsWaiting) { text = remote.WaitingText; bg = "WarnBg"; fg = "Warn"; }
            else if (!string.IsNullOrEmpty(remote.LastError)) { text = "Not running"; bg = "BadBg"; fg = "Bad"; }
            else { text = "Off"; bg = "BtnBg"; fg = "Muted"; }
            state.Text = text;
            Ui.Ref(pill, Border.BackgroundProperty, bg);
            Ui.Ref(state, TextBlock.ForegroundProperty, fg);
            var err = Txt("PhoneError");
            err.Visibility = string.IsNullOrEmpty(remote.LastError) || remote.IsRunning ? Visibility.Collapsed : Visibility.Visible;
            err.Text = "Last error: " + remote.LastError;
        }

        void RebuildUrls(RemoteService remote)
        {
            var list = Get<StackPanel>("UrlList");
            List<PhoneUrl> urls = remote.IsRunning ? remote.LanUrls() : new List<PhoneUrl>();
            string sig = string.Join("|", urls.Select(x => x.Url));
            if ((string)list.Tag == sig) return;
            list.Tag = sig;
            list.Children.Clear();
            if (urls.Count == 0)
            {
                list.Children.Add(Ui.Text(remote.IsRunning ? "No network address was found. Connect this PC to your Wi-Fi or Ethernet." : "Addresses appear here once phone access is on.", "Muted", false, 12.5, true));
                return;
            }
            foreach (PhoneUrl url in urls)
            {
                string u = url.Url;
                if (url.Note.Length > 0) list.Children.Add(Ui.Text(url.Note, "Muted", false, 12, true));
                var row = new Grid { Margin = new Thickness(0, 0, 0, 6) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var box = new Border { CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 6, 10, 6) };
                Ui.Ref(box, Border.BackgroundProperty, "Card2");
                var t = Ui.Text(u, "Text", true, 14);
                t.FontFamily = new System.Windows.Media.FontFamily("Consolas");
                box.Child = t;
                var copy = Ui.Button("Copy", () => { if (Ui.CopyText(u)) Ctx.SetStatus("Copied " + u); else Ctx.SetStatus("Clipboard busy. Try Copy again.", true); }, "Small");
                copy.Margin = new Thickness(8, 0, 0, 0);
                Grid.SetColumn(copy, 1);
                row.Children.Add(box); row.Children.Add(copy);
                list.Children.Add(row);
            }
        }

        void RebuildDevices(RemoteService remote)
        {
            List<DeviceInfo> list = remote.Tokens.List();
            string sig = string.Join("|", list.Select(d => d.Id + d.LastSeenMs / 60000));
            if (sig == deviceSignature) return;
            deviceSignature = sig;
            devices.Clear();
            DateTime now = Ctx.NowUtc;
            foreach (DeviceInfo d in list)
            {
                string id = d.Id;
                var revoke = Ui.Button("Revoke", () =>
                {
                    Ctx.Host.Remote.Tokens.Revoke(id);
                    Ctx.SetStatus("Signed out " + d.Name + ".");
                    deviceSignature = null; Reload();
                }, "Small", "Sign this phone out");
                devices.Row(Cell.Of(d.Name, null, true), Cell.Of(Epoch.ToUtc(d.CreatedMs).ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), "Muted"),
                    Cell.Of(Fmt.Ago(Epoch.ToUtc(d.LastSeenMs), now), "Muted"), Cell.Of(d.LastAddress ?? "", "Muted"), revoke);
            }
            devices.SetEmpty("No phones are paired.");
            Get<Button>("RevokeAll").IsEnabled = list.Count > 0;
        }
    }
}
