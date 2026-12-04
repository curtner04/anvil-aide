using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using AnvilAide.Core;
using AnvilAide.Engine;
using AnvilAide.Remote;
using Microsoft.Win32;

namespace AnvilAide.App
{
    /// <summary>
    /// The desktop window: a header (state, Start/Stop, I'm playing, Resume, Restart, Changelog, Export / import), the attention
    /// banner and eight tab pages over <see cref="IDesktopHost"/>. This class wires the shell; each page lives in src\App\Pages.
    /// The host may be null: then the engine failed to start and an error panel replaces the tabs.
    /// </summary>
    public sealed class AppWindow
    {
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        public readonly Window Window;
        public readonly UiContext Context;
        public readonly List<PageBase> Pages = new List<PageBase>();
        readonly IDesktopHost host;
        readonly DispatcherTimer timer;
        readonly List<TabItem> tabs = new List<TabItem>();
        TrayIcon tray;
        int ticks;
        int refreshQueued;
        bool allowClose, leaving, waitingForIdle;
        /// <summary>Off for the self-test and screenshot runs (no tray icon).</summary>
        public bool TrayEnabled = true;
        RemoteStatus lastStatus;
        bool? shownRunning;
        string lastRefreshError;

        public AppWindow(IDesktopHost host, string engineError, bool demo)
        {
            this.host = host;
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("MainWindow.xaml"))
                Window = (Window)XamlReader.Load(stream);

            Context = new UiContext { Host = host, Window = Window, IsDemo = demo, Prefs = UiPrefs.Load() };
            Context.StatusLine = SetStatus;
            Context.SelectTab = SelectTab;
            Context.PrefsChanged = what => ApplyPrefs();
            Context.OpenSettingsSection = caption =>
            {
                var settingsPage = Pages.OfType<SettingsPage>().FirstOrDefault();
                if (settingsPage == null) return false;
                SelectTab(settingsPage.Title);
                return settingsPage.OpenSection(caption);
            };
            Context.OpenTaskCard = id =>
            {
                var dashboard = Pages.OfType<DashboardPage>().FirstOrDefault();
                if (dashboard == null) return false;
                SelectTab(dashboard.Title);
                return dashboard.OpenCard(id);
            };
            Theme.Apply(Window.Resources, Context.Prefs.Theme);

            Get<TextBlock>("VersionText").Text = "v" + Release.Version;
            if (demo) Get<Border>("DemoPill").Visibility = Visibility.Visible;
            Window.Title = demo ? "Anvil Aide (demo)" : "Anvil Aide";
            LoadIcon();

            Settings settings = null;
            if (host != null)
            {
                try { settings = host.GetSettings(); } catch (Exception ex) { Log.Error("Reading settings failed", ex); }
            }
            if (settings != null) { Window.Width = settings.WindowWidth; Window.Height = settings.WindowHeight; }

            Get<Button>("ChangelogButton").Click += (s, e) => ShowChangelog();
            Get<Button>("Transfer").Click += (s, e) => Guarded(Transfer);
            Get<Button>("Restart").Click += (s, e) => Guarded(Restart);
            Get<Button>("CloseGame").Click += (s, e) => Context.ConfirmCloseInstance();
            Get<Button>("ExitApp").Click += (s, e) => RequestExit();
            Get<Button>("StartStop").Click += (s, e) => Context.Run(lastStatus != null && lastStatus.Running ? RemoteCommands.Stop : RemoteCommands.Start);
            Get<Button>("Play30").Click += (s, e) => Pause(30);
            Get<Button>("Play60").Click += (s, e) => Pause(60);
            Get<Button>("Play120").Click += (s, e) => Pause(120);
            Get<Button>("ResumeButton").Click += (s, e) => Context.Run(RemoteCommands.Resume);
            Get<Button>("BannerResume").Click += (s, e) => Context.Run(RemoteCommands.Resume);
            Get<Button>("BannerTeach").Click += (s, e) =>
            {
                var teach = Pages.OfType<TeachPage>().FirstOrDefault();
                if (teach == null) return;
                SelectTab(teach.Title);
                teach.PickNewestUnknown();
            };

            if (host == null)
            {
                Get<TabControl>("Tabs").Visibility = Visibility.Collapsed;
                Get<Border>("EngineError").Visibility = Visibility.Visible;
                Get<TextBlock>("EngineErrorText").Text = FirstLine(engineError);
                Get<TextBox>("EngineErrorDetail").Text = engineError ?? "";
                Get<Button>("EngineErrorCopy").Click += (s, e) => Ui.CopyText(engineError ?? "");
                Get<Button>("EngineErrorRestart").Click += (s, e) => Guarded(Restart);
                foreach (string n in new[] { "StartStop", "Play30", "Play60", "Play120", "ResumeButton", "CloseGame" }) Get<Button>(n).IsEnabled = false;
                Get<TextBlock>("StateText").Text = "Engine stopped";
                SetStatus("The engine could not start. Nothing was sent to the game.", true);
            }
            else
            {
                AddPage("TabDashboard", new DashboardPage(Context));
                AddPage("TabResearch", new ResearchPage(Context));
                AddPage("TabPvp", new PvpPage(Context));
                AddPage("TabGear", new GearPage(Context));
                AddPage("TabPets", new PetsPage(Context));
                AddPage("TabMounts", new MountsPage(Context));
                AddPage("TabClan", new ClanPage(Context));
                AddPage("TabWar", new WarPage(Context));
                AddPage("TabTeach", new TeachPage(Context));
                AddPage("TabPhone", new PhonePage(Context));
                AddPage("TabSettings", new SettingsPage(Context));
                AddPage("TabLog", new LogView(Context));
                Get<TabControl>("Tabs").SelectionChanged += OnTabChanged;
                host.Changed += QueueRefresh;
            }

            timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            timer.Tick += (s, e) => OnTick();

            Window.SourceInitialized += (s, e) => ApplyTitleBar();
            Window.Loaded += (s, e) => OnLoaded();
            Window.Closing += OnClosing;
            Window.StateChanged += (s, e) => { if (Window.WindowState == WindowState.Minimized && Context.Prefs.MinimizeToTray && tray != null) HideToTray(); };
            Window.Closed += (s, e) => Cleanup();
            SystemEvents.UserPreferenceChanged += OnSystemPreferenceChanged;
        }

        // ------------------------------------------------------------------ helpers

        T Get<T>(string name) where T : class
        {
            var element = Window.FindName(name) as T;
            if (element == null) throw new InvalidOperationException("The window is missing the control '" + name + "'.");
            return element;
        }

        static string FirstLine(string text)
        {
            if (string.IsNullOrEmpty(text)) return "Unknown error.";
            int i = text.IndexOfAny(new[] { '\r', '\n' });
            return i < 0 ? text : text.Substring(0, i);
        }

        void AddPage(string tabName, PageBase page)
        {
            var tab = Get<TabItem>(tabName);
            tab.Content = page.Root;
            Pages.Add(page);
            tabs.Add(tab);
        }

        PageBase CurrentPage
        {
            get
            {
                int i = Get<TabControl>("Tabs").SelectedIndex;
                return i >= 0 && i < Pages.Count ? Pages[i] : null;
            }
        }

        public void SelectTab(string name)
        {
            for (int i = 0; i < Pages.Count; i++)
                if (string.Equals(Pages[i].Title, name, StringComparison.OrdinalIgnoreCase))
                {
                    Get<TabControl>("Tabs").SelectedIndex = i;
                    return;
                }
        }

        void SetStatus(string text, bool error)
        {
            var status = Get<TextBlock>("Status");
            status.Text = text ?? "";
            Ui.Ref(status, TextBlock.ForegroundProperty, error ? "Bad" : "Muted");
        }

        void LoadIcon()
        {
            try
            {
                string baseDir = AppDomain.CurrentDomain.BaseDirectory;
                string png = Path.Combine(baseDir, @"assets\AA.png");
                string ico = Path.Combine(baseDir, @"assets\AA.ico");
                if (File.Exists(ico)) Window.Icon = BitmapFrame.Create(new Uri(ico));
                if (File.Exists(png))
                {
                    var image = new BitmapImage();
                    image.BeginInit();
                    image.UriSource = new Uri(png);
                    image.CacheOption = BitmapCacheOption.OnLoad;
                    image.EndInit();
                    image.Freeze();
                    Get<Image>("Logo").Source = image;
                }
            }
            catch (Exception ex) { Log.Warn("Could not load the window icon: " + ex.Message); }
        }

        /// <summary>Runs a user action, reporting failures in a message box instead of crashing the window.</summary>
        void Guarded(Action action)
        {
            try { action(); }
            catch (Exception ex)
            {
                Log.Error("Action failed", ex);
                MessageBox.Show(Window, ex.Message, "Anvil Aide");
            }
        }

        // ------------------------------------------------------------------ theme

        void ApplyPrefs()
        {
            Theme.Apply(Window.Resources, Context.Prefs.Theme);
            ApplyTitleBar();
            if (lastStatus != null) UpdateHeader(lastStatus);
        }

        void ApplyTitleBar()
        {
            try
            {
                IntPtr hwnd = new WindowInteropHelper(Window).EnsureHandle();
                int dark = Theme.IsDark ? 1 : 0;
                if (DwmSetWindowAttribute(hwnd, 20, ref dark, sizeof(int)) != 0) DwmSetWindowAttribute(hwnd, 19, ref dark, sizeof(int));
            }
            catch (Exception) { /* older Windows: the title bar stays as it is */ }
        }

        void OnSystemPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            if (e.Category != UserPreferenceCategory.General || Context.Prefs.Theme != "auto") return;
            Window.Dispatcher.BeginInvoke(new Action(ApplyPrefs));
        }

        // ------------------------------------------------------------------ lifetime

        public void InstallTray()
        {
            if (tray != null || !TrayEnabled) return;
            tray = new TrayIcon(
                open: ShowFromTray,
                startStopClick: () => Context.Run(lastStatus != null && lastStatus.Running ? RemoteCommands.Stop : RemoteCommands.Start),
                playing: () => Pause(60),
                exit: () => Window.Dispatcher.BeginInvoke(new Action(RequestExit)));
        }

        void OnLoaded()
        {
            if (host != null)
            {
                StartPhoneIfEnabled();
                InstallTray();
                Refresh(true);
                timer.Start();
                bool first = false;
                try { first = string.IsNullOrEmpty(host.GetSettings().InstanceId); } catch (Exception) { }
                if (first)
                {
                    SelectTab("Settings");
                    SetStatus("First run: choose the BlueStacks instance that has Forge Master.", false);
                }
                else CurrentPage?.Shown();
            }
        }

        void StartPhoneIfEnabled()
        {
            try
            {
                if (RemoteOptions.Load().Enabled && !host.Remote.IsRunning) host.Remote.Start();
            }
            catch (Exception ex) { Log.Warn("Phone access did not start: " + ex.Message); }
        }

        void Cleanup()
        {
            timer.Stop();
            SystemEvents.UserPreferenceChanged -= OnSystemPreferenceChanged;
            if (host != null) host.Changed -= QueueRefresh;
            if (tray != null) { tray.Dispose(); tray = null; }
        }

        void HideToTray()
        {
            Window.Hide();
            if (!Context.Prefs.TrayHintShown && tray != null)
            {
                tray.Balloon("Anvil Aide is still running", "Use the tray icon to open it again or to exit.");
                Context.Prefs.TrayHintShown = true;
                Context.Prefs.Save();
            }
        }

        /// <summary>Shows and activates the window (tray Open, or a second launch asking the running instance to come forward). Safe from any thread.</summary>
        public void ShowFromTray()
        {
            Window.Dispatcher.BeginInvoke(new Action(() =>
            {
                Window.Show();
                if (Window.WindowState == WindowState.Minimized) Window.WindowState = WindowState.Normal;
                Window.Activate();
            }));
        }

        /// <summary>Windows is logging off or shutting down: let the window close so the engine is disposed (Program's finally).</summary>
        public void AllowCloseForSessionEnd() { allowClose = true; }

        void OnClosing(object sender, CancelEventArgs e)
        {
            if (allowClose) { SaveWindowSize(); return; }
            e.Cancel = true;
            if (Context.Prefs.CloseToTray && tray != null) HideToTray();
            else Window.Dispatcher.BeginInvoke(new Action(RequestExit));   // not inside Closing: Close() must not be called from there
        }

        /// <summary>Closes without asking (self-test and screenshot runs).</summary>
        public void ForceClose()
        {
            allowClose = true;
            Window.Close();
        }

        /// <summary>Exit: save edits, let a running task finish (never interrupted), stop the engine, close.</summary>
        public async void RequestExit()
        {
            if (leaving) return;
            leaving = true;
            try
            {
                if (!Window.IsVisible) ShowFromTray();   // a prompt or an invalid-setting message must not appear behind a hidden window
                if (!SavePendingEdits()) { leaving = false; return; }
                if (host != null)
                {
                    if (host.IsBusy)
                    {
                        var answer = MessageBox.Show(Window, "A task is running. Anvil Aide will let it finish, then exit.\n\nWait and exit?", "Anvil Aide", MessageBoxButton.OKCancel, MessageBoxImage.Question);
                        if (answer != MessageBoxResult.OK) { leaving = false; return; }
                        SetStatus("Finishing the current task, then exiting...", false);
                    }
                    bool idle = await Task.Run(() => host.StopAndWait(TimeSpan.FromMinutes(10)));
                    if (!idle)
                    {
                        MessageBox.Show(Window, "The running task did not finish in time, so Anvil Aide stays open. Try again in a moment.", "Anvil Aide");
                        leaving = false;
                        return;
                    }
                }
                allowClose = true;
                Window.Close();
            }
            catch (Exception ex)
            {
                Log.Error("Exit failed", ex);
                leaving = false;
                MessageBox.Show(Window, ex.Message, "Anvil Aide");
            }
        }

        bool SavePendingEdits()
        {
            foreach (PageBase page in Pages)
                if (page.Dirty && !page.SavePending())
                {
                    SelectTab(page.Title);
                    return false;
                }
            return true;
        }

        void SaveWindowSize()
        {
            if (host == null || Window.WindowState != WindowState.Normal || !(Window.ActualWidth > 0)) return;
            try
            {
                Settings s = host.GetSettings();
                if (Math.Abs(s.WindowWidth - Window.ActualWidth) < 4 && Math.Abs(s.WindowHeight - Window.ActualHeight) < 4) return;
                s.WindowWidth = Window.ActualWidth;
                s.WindowHeight = Window.ActualHeight;
                host.SaveSettings(s);
            }
            catch (Exception ex) { Log.Warn("Could not save the window size: " + ex.Message); }
        }

        // ------------------------------------------------------------------ refresh

        void QueueRefresh()
        {
            if (Interlocked.Exchange(ref refreshQueued, 1) == 1) return;
            Window.Dispatcher.BeginInvoke(new Action(() => { Interlocked.Exchange(ref refreshQueued, 0); Refresh(true); }));
        }

        void OnTick()
        {
            ticks++;
            Refresh(ticks % 5 == 0);
        }

        void OnTabChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!ReferenceEquals(e.OriginalSource, Get<TabControl>("Tabs"))) return;   // a ComboBox inside a page raises this too
            CurrentPage?.Shown();
        }

        public void Refresh(bool reloadPage)
        {
            if (host == null) return;
            try
            {
                RemoteStatus status = host.GetStatus();
                if (status == null) return;
                lastStatus = status;
                lastRefreshError = null;
                Context.Status = status;
                Context.ClockOffsetMs = status.ServerNowMs - Epoch.Ms(DateTime.UtcNow);
                UpdateHeader(status);
                PageBase page = CurrentPage;
                if (page != null)
                {
                    if (reloadPage && page.ReloadOnTimer) page.Reload();
                    page.Tick();
                }
            }
            catch (Exception ex)
            {
                // Once a second: log a new kind of failure, not the same one over and over.
                if (ex.Message != lastRefreshError) { lastRefreshError = ex.Message; Log.Error("Refresh failed", ex); }
                SetStatus("The engine did not answer: " + ex.Message, true);
            }
        }

        void UpdateHeader(RemoteStatus s)
        {
            DateTime now = DateTime.UtcNow;
            var pill = Get<Border>("StatePill");
            var text = Get<TextBlock>("StateText");
            string bg, fg;
            switch (s.State)
            {
                case "working": bg = "WarnBg"; fg = "Warn"; break;
                case "idle": bg = "GoodBg"; fg = "Good"; break;
                case "paused": bg = "WarnBg"; fg = "Warn"; break;
                case "attention": case "error": bg = "BadBg"; fg = "Bad"; break;
                default: bg = "BtnBg"; fg = "Muted"; break;
            }
            text.Text = string.IsNullOrEmpty(s.StateText) ? (s.State ?? "") : s.StateText;
            Ui.Ref(pill, Border.BackgroundProperty, bg);
            Ui.Ref(text, TextBlock.ForegroundProperty, fg);

            bool paused = s.PausedUntilMs.HasValue && Context.ToUtc(s.PausedUntilMs.Value) > now;
            var activity = Get<TextBlock>("ActivityText");
            if (paused) activity.Text = "You are playing until " + Fmt.Clock(Context.ToUtc(s.PausedUntilMs.Value)) + " (" + Fmt.Duration(Context.ToUtc(s.PausedUntilMs.Value) - now) + " left)";
            else activity.Text = s.Activity ?? "";

            Get<Button>("CloseGame").IsEnabled = s.InstanceOpen != false;   // like the Dashboard's Close: off only when the instance is known closed

            var startStop = Get<Button>("StartStop");
            if (shownRunning != s.Running)
            {
                shownRunning = s.Running;
                startStop.Content = s.Running ? "Stop" : "Start";
                startStop.SetResourceReference(FrameworkElement.StyleProperty, s.Running ? "Ghost" : "Primary");
            }
            Get<Button>("ResumeButton").IsEnabled = paused;
            
            bool attention = !string.IsNullOrEmpty(s.Attention) || s.State == "attention";
            Get<Border>("Banner").Visibility = attention ? Visibility.Visible : Visibility.Collapsed;
            if (attention) Get<TextBlock>("BannerText").Text = string.IsNullOrEmpty(s.Attention) ? "Open the Log tab for details." : s.Attention;
            bool unknownScreen = attention && !Context.IsDemo && s.Attention != null
                && (s.Attention.IndexOf("does not know", StringComparison.OrdinalIgnoreCase) >= 0 || s.Attention.IndexOf("unknown screen", StringComparison.OrdinalIgnoreCase) >= 0);
            Get<Button>("BannerTeach").Visibility = unknownScreen ? Visibility.Visible : Visibility.Collapsed;
            string title = (Context.IsDemo ? "Anvil Aide (demo)" : "Anvil Aide") + (attention ? " - needs you" : "");
            if (Window.Title != title) Window.Title = title;
            if (tray != null) tray.Update(s.Running, attention);
        }

        void Pause(int minutes)
        {
            Context.Run(RemoteCommands.Pause, UiContext.Args("minutes", minutes));
        }

        // ------------------------------------------------------------------ standard buttons

        void ShowChangelog()
        {
            var box = new TextBox
            {
                Text = Program.History(), IsReadOnly = true, TextWrapping = TextWrapping.Wrap, FontFamily = new FontFamily("Consolas"), FontSize = 12.5,
                BorderThickness = new Thickness(0), Padding = new Thickness(14), AcceptsReturn = true
            };
            box.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Auto);
            var dialog = new Window
            {
                Title = "Anvil Aide changelog", Width = 720, Height = 560, Owner = Window, Content = box, Icon = Window.Icon, WindowStartupLocation = WindowStartupLocation.CenterOwner
            };
            dialog.SetResourceReference(Window.BackgroundProperty, "Card");
            dialog.SetResourceReference(Window.ForegroundProperty, "Text");
            dialog.Resources.MergedDictionaries.Add(Window.Resources);
            dialog.ShowDialog();
        }

        /// <summary>
        /// Idle guard shared by Restart and Export / import: when a task is running, wait (never interrupt) for it to finish.
        /// Returns false when the user declined or the task did not finish in time.
        /// </summary>
        public async Task<bool> WaitUntilIdle(string what)
        {
            if (Context.CheckingConnection)
            {
                MessageBox.Show(Window, "Wait for the connection check to finish, then try again.", "Anvil Aide");
                return false;
            }
            if (host == null) return true;
            waitingForIdle = true;
            Get<Button>("Restart").IsEnabled = false;
            Get<Button>("Transfer").IsEnabled = false;
            try
            {
                // Not busy right now is not enough: a task could start between this check and the window closing.
                // So the engine is always asked to stop starting new tasks first; when that is instant, nothing was running.
                if (!host.IsBusy)
                {
                    SetStatus("Stopping the engine, then " + what + "...", false);
                    bool quick = await Task.Run(() => host.StopAndWait(TimeSpan.FromSeconds(5)));
                    if (quick) return true;
                }
                var answer = MessageBox.Show(Window, "A task is running. Anvil Aide never interrupts one: it will finish it, stop starting new ones, then " + what + ".\n\nContinue?", "Anvil Aide", MessageBoxButton.OKCancel, MessageBoxImage.Question);
                if (answer != MessageBoxResult.OK)
                {
                    SetStatus("Cancelled. The engine is stopped: press Start to continue.", false);
                    return false;
                }
                SetStatus("Waiting for the running task to finish, then " + what + "...", false);
                bool idle = await Task.Run(() => host.StopAndWait(TimeSpan.FromMinutes(10)));
                if (!idle)
                {
                    MessageBox.Show(Window, "The task did not finish in time, so nothing was changed. The engine is stopped: press Start to continue.", "Anvil Aide");
                    return false;
                }
                return true;
            }
            finally
            {
                waitingForIdle = false;
                Get<Button>("Restart").IsEnabled = true;
                Get<Button>("Transfer").IsEnabled = true;
            }
        }

        async void Restart()
        {
            if (waitingForIdle) return;
            try
            {
                if (!SavePendingEdits()) return;
                bool wasRunning = host != null && host.GetStatus().Running;
                if (!await WaitUntilIdle("restart")) return;
                SaveWindowSize();
                if (wasRunning) RestartResume.Mark();   // WaitUntilIdle stopped the engine: the new instance starts it again
                using (var child = AppShared.AppRestart.Prepare())
                {
                    allowClose = true;
                    Window.Close();
                }
            }
            catch (Exception ex)
            {
                Log.Error("Restart failed", ex);
                MessageBox.Show(Window, ex.Message, "Anvil Aide");
            }
        }

        async void Transfer()
        {
            if (waitingForIdle) return;
            try
            {
                if (!SavePendingEdits()) return;
                string folder = AppDomain.CurrentDomain.BaseDirectory;
                string helper = AppShared.ConfigurationTransfer.Find(folder, true);
                if (helper == null) throw new IOException("Configuration Transfer is missing. Restore the app's helper from its package.");
                if (!await WaitUntilIdle("open Export / import")) return;
                SaveWindowSize();
                AppShared.ConfigurationTransfer.Start(helper, folder, Paths.Data, true);
                allowClose = true;
                Window.Close();
            }
            catch (Exception ex)
            {
                Log.Error("Export / import failed", ex);
                MessageBox.Show(Window, ex.Message, "Anvil Aide");
            }
        }
    }
}
