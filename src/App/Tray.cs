using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using AnvilAide.Core;

namespace AnvilAide.App
{
    /// <summary>
    /// The notification-area icon: Open, Start/Stop, I'm playing 60 min and Exit. Events arrive on the UI thread (the icon is created
    /// there). Exit is not handled here; the window asks the engine to finish its task first.
    /// </summary>
    public sealed class TrayIcon : IDisposable
    {
        readonly NotifyIcon icon;
        readonly ToolStripMenuItem startStop;
        readonly Icon appIcon;
        string lastKey;

        public TrayIcon(Action open, Action startStopClick, Action playing, Action exit)
        {
            string ico = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"assets\AA.ico");
            try { appIcon = File.Exists(ico) ? new Icon(ico) : null; } catch (Exception ex) { Log.Warn("Tray icon could not be loaded: " + ex.Message); }

            var menu = new ContextMenuStrip();
            var openItem = new ToolStripMenuItem("Open Anvil Aide") { Font = new Font(SystemFonts.MenuFont, FontStyle.Bold) };
            openItem.Click += (s, e) => open();
            startStop = new ToolStripMenuItem("Start");
            startStop.Click += (s, e) => startStopClick();
            var playItem = new ToolStripMenuItem("I'm playing (60 min)");
            playItem.Click += (s, e) => playing();
            var exitItem = new ToolStripMenuItem("Exit");
            exitItem.Click += (s, e) => exit();
            menu.Items.Add(openItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(startStop);
            menu.Items.Add(playItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(exitItem);

            icon = new NotifyIcon { Icon = appIcon ?? SystemIcons.Application, Text = "Anvil Aide", ContextMenuStrip = menu, Visible = true };
            icon.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) open(); };
        }

        /// <summary>Keeps the menu text and tooltip in step with the engine.</summary>
        public void Update(bool isRunning, bool needsAttention)
        {
            string key = isRunning + "/" + needsAttention;
            if (key == lastKey) return;
            lastKey = key;
            startStop.Text = isRunning ? "Stop" : "Start";
            icon.Text = needsAttention ? "Anvil Aide - needs you" : isRunning ? "Anvil Aide - running" : "Anvil Aide - stopped";
        }

        public void Balloon(string title, string text)
        {
            try { icon.ShowBalloonTip(4000, title, text, ToolTipIcon.Info); } catch (Exception) { }
        }

        public void Dispose()
        {
            icon.Visible = false;
            icon.Dispose();
            if (appIcon != null) appIcon.Dispose();
        }
    }
}
