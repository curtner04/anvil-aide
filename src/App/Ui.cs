using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using AnvilAide.Core;
using AnvilAide.Engine;
using AnvilAide.Remote;
using Frame = AnvilAide.Vision.Frame;

namespace AnvilAide.App
{
    /// <summary>Small per-user UI preferences (theme, tray behaviour). Kept in ui.json beside settings.json so Export / import carries it.</summary>
    public sealed class UiPrefs
    {
        /// <summary>"auto" (follow Windows), "light" or "dark".</summary>
        public string Theme = "auto";
        /// <summary>The close button hides the window to the tray instead of exiting.</summary>
        public bool CloseToTray;
        /// <summary>Minimising hides the window to the tray.</summary>
        public bool MinimizeToTray;
        public bool TrayHintShown;
        /// <summary>The Settings sections left open (their headings, 0.3.16). Null or empty: every section starts closed.</summary>
        public List<string> OpenSettingsSections;
        /// <summary>The Dashboard task cards left open (task ids, 0.5.1). Null or empty: every card starts closed.</summary>
        public List<string> OpenTaskCards;

        public static string FilePath { get { return Path.Combine(Paths.Data, "ui.json"); } }

        public static UiPrefs Load()
        {
            try
            {
                string text = AtomicFile.ReadAllTextOrNull(FilePath);
                UiPrefs p;
                if (text != null && Json.TryDeserialize(text, out p) && p != null) { p.Normalize(); return p; }
            }
            catch (Exception ex) { Log.Warn("ui.json could not be read: " + ex.Message); }
            return new UiPrefs();
        }

        public void Normalize() { if (Theme != "light" && Theme != "dark") Theme = "auto"; }

        public void Save()
        {
            try { Normalize(); AtomicFile.WriteAllText(FilePath, Json.SerializeIndented(this)); }
            catch (Exception ex) { Log.Warn("ui.json could not be saved: " + ex.Message); }
        }
    }

    /// <summary>What every page needs from the window: the host, status text, tab switching and command helpers.</summary>
    public sealed class UiContext
    {
        public IDesktopHost Host;
        public Window Window;
        public UiPrefs Prefs;
        public bool IsDemo;
        /// <summary>A connection check is running (Restart waits for it).</summary>
        public bool CheckingConnection;
        /// <summary>The newest status from the host (null until the first refresh).</summary>
        public RemoteStatus Status;
        /// <summary>Server clock minus this PC's clock in ms (phone API times are server epoch ms).</summary>
        public long ClockOffsetMs;
        public Action<string, bool> StatusLine = (text, error) => { };
        public Action<string> SelectTab = name => { };
        public Action<string> PrefsChanged = what => { };
        /// <summary>Selects the Settings tab and opens one of its sections (by caption); false when there is no such section.</summary>
        public Func<string, bool> OpenSettingsSection = caption => false;
        /// <summary>Selects the Dashboard and opens one task's card (by task id); false when there is no such card.</summary>
        public Func<string, bool> OpenTaskCard = id => false;

        public Dispatcher Dispatcher { get { return Window.Dispatcher; } }
        public DateTime NowUtc { get { return DateTime.UtcNow; } }
        public bool HasHost { get { return Host != null; } }

        public DateTime ToUtc(long serverMs) { return Epoch.ToUtc(serverMs - ClockOffsetMs); }

        public void SetStatus(string text, bool error = false) { StatusLine(text, error); }

        /// <summary>Runs a host command on the UI thread (they are quick queue posts) and reports the outcome in the status line.</summary>
        public CommandResult Run(string command, Dictionary<string, object> args = null)
        {
            if (Host == null) return CommandResult.Fail("The engine is not running.");
            try
            {
                CommandResult r = Host.Execute(command, args ?? new Dictionary<string, object>());
                SetStatus(r == null ? "No answer from the engine." : (r.Message ?? (r.Ok ? "Done." : "Not done.")), r == null || !r.Ok);
                return r;
            }
            catch (Exception ex)
            {
                Log.Error("Command " + command + " failed", ex);
                SetStatus(ex.Message, true);
                return CommandResult.Fail(ex.Message);
            }
        }

        /// <summary>Asks, then closes the BlueStacks instance chosen in Settings (Dashboard's Close and the header's Close game).</summary>
        public void ConfirmCloseInstance()
        {
            string name = Status == null ? "" : Status.InstanceName;
            if (MessageBox.Show(Window, "Close the BlueStacks instance" + (string.IsNullOrEmpty(name) ? "" : " \"" + name + "\"") + "?\n\nOnly the instance chosen in Settings is closed. A running task finishes first.", "Close instance", MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK)
                Run(RemoteCommands.CloseInstance);
        }

        public static Dictionary<string, object> Args(params object[] pairs)
        {
            var d = new Dictionary<string, object>();
            for (int i = 0; i + 1 < pairs.Length; i += 2) d[(string)pairs[i]] = pairs[i + 1];
            return d;
        }
    }

    /// <summary>Base for a tab page. The root is built from embedded XAML text; the window calls the hooks below.</summary>
    public abstract class PageBase
    {
        protected readonly UiContext Ctx;
        public FrameworkElement Root { get; protected set; }
        /// <summary>Names the self-test requires in <see cref="Root"/>.</summary>
        public abstract string[] RequiredNames { get; }
        /// <summary>The tab header, for messages.</summary>
        public abstract string Title { get; }
        /// <summary>Reload from the host on a timer while visible (off for pages with unsaved edits).</summary>
        public virtual bool ReloadOnTimer { get { return true; } }

        protected PageBase(UiContext ctx) { Ctx = ctx; }

        protected T Get<T>(string name) where T : class
        {
            var e = Root.FindName(name) as T;
            if (e == null) throw new InvalidOperationException(Title + " page is missing the control '" + name + "'.");
            return e;
        }

        protected TextBlock Txt(string name) { return Get<TextBlock>(name); }

        /// <summary>The tab was selected.</summary>
        public virtual void Shown() { Reload(); }
        /// <summary>Pull data from the host and rebuild what changed.</summary>
        public virtual void Reload() { }
        /// <summary>Once a second while visible: cheap updates (countdowns).</summary>
        public virtual void Tick() { }

        /// <summary>True when there are unsaved edits.</summary>
        public virtual bool Dirty { get { return false; } }
        /// <summary>Saves unsaved edits; returns false (after telling the user) when they are invalid.</summary>
        public virtual bool SavePending() { return true; }
    }

    public static class Ui
    {
        public static FrameworkElement Load(string xaml)
        {
            return (FrameworkElement)XamlReader.Parse(xaml);
        }

        public const string Ns = "xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"";

        public static void Ref(FrameworkElement element, DependencyProperty property, string key)
        {
            element.SetResourceReference(property, key);
        }

        public static TextBlock Text(string text, string foregroundKey = null, bool bold = false, double size = 0, bool wrap = false)
        {
            var t = new TextBlock { Text = text ?? "", TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap, VerticalAlignment = VerticalAlignment.Center };
            if (!wrap) t.TextTrimming = TextTrimming.CharacterEllipsis;
            if (foregroundKey != null) Ref(t, TextBlock.ForegroundProperty, foregroundKey);
            if (bold) t.FontWeight = FontWeights.SemiBold;
            if (size > 0) t.FontSize = size;
            return t;
        }

        public static Border Pill(string text, string foregroundKey, string backgroundKey, double size = 11)
        {
            var b = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(8, 1, 8, 1), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left };
            Ref(b, Border.BackgroundProperty, backgroundKey);
            var t = new TextBlock { Text = text, FontSize = size, FontWeight = FontWeights.SemiBold };
            Ref(t, TextBlock.ForegroundProperty, foregroundKey);
            b.Child = t;
            return b;
        }

        public static Button Button(string content, Action click, string styleKey = null, string tooltip = null)
        {
            var b = new Button { Content = content };
            if (styleKey != null) b.SetResourceReference(FrameworkElement.StyleProperty, styleKey);
            if (tooltip != null) b.ToolTip = tooltip;
            if (click != null) b.Click += (s, e) => click();
            return b;
        }

        /// <summary>Foreground key for a signed change: green up, red down, muted when about zero.</summary>
        public static string ChangeKey(double percent)
        {
            if (double.IsNaN(percent) || Math.Abs(percent) < 0.05) return "Muted";
            return percent > 0 ? "Good" : "Bad";
        }

        /// <summary>Decodes PNG bytes into a frozen bitmap at the given height (safe to call on any thread).</summary>
        public static BitmapSource Png(byte[] png, int decodeHeight)
        {
            if (png == null || png.Length == 0) return null;
            var image = new BitmapImage();
            using (var ms = new MemoryStream(png))
            {
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                if (decodeHeight > 0) image.DecodePixelHeight = decodeHeight;
                image.StreamSource = ms;
                image.EndInit();
            }
            image.Freeze();
            return image;
        }

        public static BitmapSource FrameImage(Frame frame, int height)
        {
            int width = Math.Max(1, (int)Math.Round(frame.Width * (height / (double)frame.Height)));
            Frame thumb = frame.Resize(width, height);
            BitmapSource source = BitmapSource.Create(thumb.Width, thumb.Height, 96, 96, PixelFormats.Bgr32, null, thumb.Bgra, thumb.Width * 4);
            source.Freeze();
            return source;
        }

        public static T Find<T>(FrameworkElement root, string name) where T : class
        {
            return root.FindName(name) as T;
        }

        public static bool CopyText(string text)
        {
            for (int attempt = 0; attempt < 3; attempt++)
            {
                try { Clipboard.SetText(text ?? ""); return true; }
                catch (System.Runtime.InteropServices.COMException) { System.Threading.Thread.Sleep(40); }
            }
            return false;
        }
    }

    public sealed class TableCol
    {
        public string Header;
        /// <summary>Width in device-independent pixels; 0 = takes the remaining width.</summary>
        public double Width;
        public bool Right;
        public TableCol(string header, double width = 0, bool right = false) { Header = header; Width = width; Right = right; }
    }

    /// <summary>One table cell: text with an optional theme colour key and weight.</summary>
    public sealed class Cell
    {
        public string Text;
        public string Key;
        public bool Bold;
        public string Tip;
        public static Cell Of(string text, string key = null, bool bold = false, string tip = null) { return new Cell { Text = text, Key = key, Bold = bold, Tip = tip }; }
    }

    /// <summary>A light grid-less table (header + rows of fixed column widths) that follows the theme and needs no data grid.</summary>
    public sealed class Table
    {
        readonly TableCol[] columns;
        readonly StackPanel body = new StackPanel();
        readonly TextBlock empty = Ui.Text("", "Muted", false, 0, true);
        int rowCount;

        public readonly StackPanel Panel = new StackPanel();

        public Table(params TableCol[] cols)
        {
            columns = cols;
            var header = MakeGrid();
            for (int i = 0; i < cols.Length; i++)
            {
                var t = Ui.Text(cols[i].Header.ToUpperInvariant(), "Muted", true, 10.5);
                t.Margin = new Thickness(8, 4, 8, 6);
                if (cols[i].Right) t.HorizontalAlignment = HorizontalAlignment.Right;
                Grid.SetColumn(t, i);
                header.Children.Add(t);
            }
            var line = new Border { BorderThickness = new Thickness(0, 0, 0, 1), Child = header };
            Ui.Ref(line, Border.BorderBrushProperty, "Border");
            empty.Margin = new Thickness(8, 10, 8, 4);
            empty.Visibility = Visibility.Collapsed;
            Panel.Children.Add(line);
            Panel.Children.Add(body);
            Panel.Children.Add(empty);
        }

        Grid MakeGrid()
        {
            var g = new Grid();
            foreach (var c in columns)
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = c.Width <= 0 ? new GridLength(1, GridUnitType.Star) : new GridLength(c.Width), MinWidth = c.Width <= 0 ? 60 : 0 });
            return g;
        }

        public int Count { get { return rowCount; } }

        public void Clear()
        {
            body.Children.Clear();
            rowCount = 0;
            empty.Visibility = Visibility.Collapsed;
        }

        /// <summary>Shown under the header while the table has no rows.</summary>
        public void SetEmpty(string message)
        {
            empty.Text = message ?? "";
            empty.Visibility = rowCount == 0 && !string.IsNullOrEmpty(message) ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <summary>Adds a row. Each cell is a string, a <see cref="Cell"/> or a UIElement. <paramref name="tintKey"/> shades the whole row.</summary>
        public Border Add(string tintKey, params object[] cells)
        {
            var grid = MakeGrid();
            for (int i = 0; i < columns.Length && i < cells.Length; i++)
            {
                FrameworkElement element;
                object c = cells[i];
                if (c is UIElement) element = (FrameworkElement)c;
                else
                {
                    Cell cell = c as Cell ?? Cell.Of(c == null ? "" : c.ToString());
                    TextBlock t = Ui.Text(cell.Text, cell.Key, cell.Bold);
                    if (cell.Tip != null) t.ToolTip = cell.Tip;
                    element = t;
                }
                element.Margin = new Thickness(8, 6, 8, 6);
                if (columns[i].Right) element.HorizontalAlignment = HorizontalAlignment.Right;
                element.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(element, i);
                grid.Children.Add(element);
            }
            var row = new Border { Child = grid, CornerRadius = new CornerRadius(4), Margin = new Thickness(0, 1, 0, 1) };
            if (tintKey != null) Ui.Ref(row, Border.BackgroundProperty, tintKey);
            else if (rowCount % 2 == 1) Ui.Ref(row, Border.BackgroundProperty, "Card2");
            body.Children.Add(row);
            rowCount++;
            empty.Visibility = Visibility.Collapsed;
            return row;
        }

        /// <summary>Adds a row without a tint.</summary>
        public Border Row(params object[] cells) { return Add(null, cells); }
    }
}
