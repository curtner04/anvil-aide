using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using AnvilAide.Core;

namespace AnvilAide.App
{
    /// <summary>
    /// The controls of a settings form (check boxes, numbers, choices, texts and secrets), each tied to one value in settings.json. Shared by the Settings
    /// page and the Dashboard's task cards (0.5.1). Controls go into <see cref="Panel"/> and are tagged with <see cref="Group"/> (a section or a card).
    /// An edit only marks its field touched; the page writes the touched fields on Save, so a value changed elsewhere (the phone, a card switch) is never
    /// overwritten by a stale copy.
    /// </summary>
    public sealed class SettingsForm
    {
        public sealed class Field
        {
            public string Label;
            public Action<Settings> Load;
            /// <summary>Writes the control into the settings; returns an error text, or null.</summary>
            public Func<Settings, string> Apply;
            /// <summary>The user changed this control since it was loaded.</summary>
            public bool Touched;
            /// <summary>The section or card the control sits in.</summary>
            public object Group;
        }

        public readonly List<Field> Fields = new List<Field>();
        /// <summary>Where the next control goes.</summary>
        public StackPanel Panel;
        /// <summary>The group the next fields belong to.</summary>
        public object Group;
        /// <summary>Called when the user edits a field (never while the form loads, nor before <see cref="Ready"/>).</summary>
        public Action<Field> Edited = f => { };
        /// <summary>Called when a field is added.</summary>
        public Action<Field> Added = f => { };
        /// <summary>False while the form is being built: control events from building are not edits.</summary>
        public bool Ready;
        bool loading;

        public bool Loading { get { return loading; } }

        public void Add(Field f)
        {
            f.Group = Group;
            Fields.Add(f);
            Added(f);
        }

        public void Touch(Field f)
        {
            if (loading || !Ready || f == null) return;
            f.Touched = true;
            Edited(f);
        }

        /// <summary>Loads the fields <paramref name="which"/> picks (all when null) from the settings; they are untouched afterwards.</summary>
        public void Load(Settings s, Func<Field, bool> which = null)
        {
            bool was = loading;
            loading = true;
            try
            {
                foreach (Field f in Fields.Where(f => which == null || which(f)))
                {
                    f.Touched = false;
                    f.Load(s);
                }
            }
            finally { loading = was; }
        }

        /// <summary>Runs code that changes controls without it counting as an edit.</summary>
        public void Quietly(Action a)
        {
            bool was = loading;
            loading = true;
            try { a(); }
            finally { loading = was; }
        }

        /// <summary>Writes the touched fields <paramref name="which"/> picks into <paramref name="s"/>. Returns the error texts (empty when all applied) and the fields that failed.</summary>
        public List<string> Apply(Settings s, Func<Field, bool> which, List<Field> failed)
        {
            var errors = new List<string>();
            foreach (Field f in Fields.Where(f => f.Touched && (which == null || which(f))))
            {
                string error = f.Apply(s);
                if (error != null) { errors.Add(error); if (failed != null) failed.Add(f); }
            }
            return errors;
        }

        // ------------------------------------------------------------------ controls

        public Grid RowGrid(string label, string hint, FrameworkElement control, double controlWidth = 230)
        {
            var g = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(controlWidth) });
            var left = new StackPanel { Margin = new Thickness(0, 0, 16, 0), VerticalAlignment = VerticalAlignment.Center };
            left.Children.Add(Ui.Text(label, null, false, 13, true));
            if (hint != null) { var h = Ui.Text(hint, "Muted", false, 12, true); h.Margin = new Thickness(0, 1, 0, 0); left.Children.Add(h); }
            control.HorizontalAlignment = HorizontalAlignment.Left;
            control.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(control, 1);
            g.Children.Add(left); g.Children.Add(control);
            Panel.Children.Add(g);
            return g;
        }

        public CheckBox Check(string label, string hint, Func<Settings, bool> get, Action<Settings, bool> set)
        {
            var box = new CheckBox { VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 0, 0, 10) };
            var content = new StackPanel();
            content.Children.Add(Ui.Text(label, null, false, 13, true));
            if (hint != null) { var h = Ui.Text(hint, "Muted", false, 12, true); h.Margin = new Thickness(0, 1, 0, 0); content.Children.Add(h); }
            box.Content = content;
            var field = new Field { Label = label, Load = s => box.IsChecked = get(s), Apply = s => { set(s, box.IsChecked == true); return null; } };
            RoutedEventHandler touched = (s, e) => Touch(field);   // Checked/Unchecked: mouse, keyboard and UI Automation all count; Load runs under 'loading'
            box.Checked += touched;
            box.Unchecked += touched;
            Panel.Children.Add(box);
            Add(field);
            return box;
        }

        public void Warning(string text, double indent = 27)
        {
            var b = new Border { Margin = new Thickness(indent, -4, 0, 10), Padding = new Thickness(10, 6, 10, 6), CornerRadius = new CornerRadius(6) };
            Ui.Ref(b, Border.BackgroundProperty, "WarnBg");
            b.Child = Ui.Text(text, "Warn", false, 12, true);
            Panel.Children.Add(b);
        }

        public void Heading(string text)
        {
            var t = new TextBlock { Text = text };
            t.SetResourceReference(FrameworkElement.StyleProperty, "Cap");
            t.Margin = new Thickness(0, 6, 0, 8);
            Panel.Children.Add(t);
        }

        public void Note(string text)
        {
            var t = Ui.Text(text, "Muted", false, 12.5, true);
            t.Margin = new Thickness(0, 0, 0, 10);
            Panel.Children.Add(t);
        }

        public void Number(string label, string hint, string suffix, double min, double max, bool integer, Func<Settings, double> get, Action<Settings, double> set)
        {
            var box = new TextBox { Width = 84 };
            System.Windows.Automation.AutomationProperties.SetName(box, label);
            Field field = null;
            box.TextChanged += (s, e) => Touch(field);
            var panel = new StackPanel { Orientation = Orientation.Horizontal };
            panel.Children.Add(box);
            if (!string.IsNullOrEmpty(suffix)) { var t = Ui.Text(suffix, "Muted", false, 12.5); t.Margin = new Thickness(8, 0, 0, 0); panel.Children.Add(t); }
            RowGrid(label, hint, panel);
            Add(field = new Field
            {
                Label = label,
                Load = s => box.Text = integer ? Math.Round(get(s)).ToString("F0", CultureInfo.InvariantCulture) : get(s).ToString(CultureInfo.InvariantCulture),
                Apply = s =>
                {
                    double v;
                    string problem = ParseNumber(box.Text, integer, out v);
                    if (problem != null) return label + ": " + problem;
                    if (v < min || v > max) return label + " must be between " + min.ToString(CultureInfo.InvariantCulture) + " and " + max.ToString(CultureInfo.InvariantCulture) + ".";
                    set(s, v);
                    return null;
                }
            });
        }

        public void Text(string label, string hint, double width, Func<Settings, string> get, Action<Settings, string> set)
        {
            var box = new TextBox { Width = width };
            System.Windows.Automation.AutomationProperties.SetName(box, label);
            var field = new Field { Label = label, Load = s => box.Text = get(s) ?? "", Apply = s => { set(s, box.Text.Trim()); return null; } };
            box.TextChanged += (s, e) => Touch(field);
            RowGrid(label, hint, box, width + 16);
            Add(field);
        }

        public void Choice(string label, string hint, string[] values, string[] names, Func<Settings, string> get, Action<Settings, string> set)
        {
            var combo = new ComboBox { Width = 190 };
            System.Windows.Automation.AutomationProperties.SetName(combo, label);
            for (int i = 0; i < values.Length; i++) combo.Items.Add(new ComboBoxItem { Content = names[i], Tag = values[i] });
            var field = new Field
            {
                Label = label,
                Load = s => { int i = Array.IndexOf(values, get(s)); combo.SelectedIndex = i < 0 ? 0 : i; },
                Apply = s => { var item = combo.SelectedItem as ComboBoxItem; if (item != null) set(s, (string)item.Tag); return null; }
            };
            combo.SelectionChanged += (s, e) => Touch(field);
            RowGrid(label, hint, combo);
            Add(field);
        }

        public void Secret(string label, string hint, Func<Settings, string> get, Action<Settings, string> set)
        {
            var hidden = new PasswordBox { Width = 190 };
            var shown = new TextBox { Width = 190, Visibility = Visibility.Collapsed };
            System.Windows.Automation.AutomationProperties.SetName(hidden, label);
            System.Windows.Automation.AutomationProperties.SetName(shown, label);
            var reveal = new CheckBox { Content = "Show", Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            var panel = new StackPanel { Orientation = Orientation.Horizontal };
            panel.Children.Add(hidden); panel.Children.Add(shown); panel.Children.Add(reveal);
            Field field = null;
            hidden.PasswordChanged += (s, e) => { if (shown.Visibility != Visibility.Visible) { shown.Text = hidden.Password; Touch(field); } };
            shown.TextChanged += (s, e) => { if (shown.Visibility == Visibility.Visible) { hidden.Password = shown.Text; Touch(field); } };
            RoutedEventHandler revealChanged = (s, e) =>
            {
                bool on = reveal.IsChecked == true;
                shown.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
                hidden.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
            };
            reveal.Checked += revealChanged;
            reveal.Unchecked += revealChanged;
            RowGrid(label, hint, panel, 290);
            Add(field = new Field { Label = label, Load = s => { string v = get(s) ?? ""; hidden.Password = v; shown.Text = v; }, Apply = s => { set(s, (hidden.Password ?? "").Trim()); return null; } });
        }

        /// <summary>
        /// Reads what was typed into a number box. Whole-number fields take grouping separators (500,000 / 500 000 / 1.000.000) and the
        /// suffixes k, m and b (500k, 1.5m); the other fields take a decimal point or comma (7,5 = 7.5). Anything that could mean two
        /// different numbers (500.000: 500 or half a million?) is refused with a message, never silently changed. Returns null when it parsed.
        /// </summary>
        public static string ParseNumber(string text, bool integer, out double value)
        {
            value = 0;
            string t = (text ?? "").Trim();
            if (t.Length == 0) return "type a " + (integer ? "whole " : "") + "number.";
            if (!integer)
            {
                double d;
                if (!double.TryParse(t.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out d) || double.IsNaN(d) || double.IsInfinity(d)) return "must be a number.";
                value = d;
                return null;
            }

            decimal multiplier = 1;
            char last = char.ToLowerInvariant(t[t.Length - 1]);
            bool suffix = last == 'k' || last == 'm' || last == 'b';
            if (suffix)
            {
                multiplier = last == 'k' ? 1000m : last == 'm' ? 1000000m : 1000000000m;
                t = t.Substring(0, t.Length - 1).TrimEnd();
            }
            if (t.Length > 24) return "that number is too large.";   // decimal.Parse throws beyond 28 digits; no setting comes near this
            decimal number;
            if (System.Text.RegularExpressions.Regex.IsMatch(t, @"^\d+$"))
                number = decimal.Parse(t, NumberStyles.None, CultureInfo.InvariantCulture);
            else if (!suffix && System.Text.RegularExpressions.Regex.IsMatch(t, @"^\d{1,3}(,\d{3})+$"))
                number = decimal.Parse(t.Replace(",", ""), NumberStyles.None, CultureInfo.InvariantCulture);
            else if (!suffix && System.Text.RegularExpressions.Regex.IsMatch(t, @"^\d{1,3}([    ]\d{3})+$"))
                number = decimal.Parse(System.Text.RegularExpressions.Regex.Replace(t, @"[    ]", ""), NumberStyles.None, CultureInfo.InvariantCulture);
            else if (!suffix && System.Text.RegularExpressions.Regex.IsMatch(t, @"^\d{1,3}(\.\d{3}){2,}$"))
                number = decimal.Parse(t.Replace(".", ""), NumberStyles.None, CultureInfo.InvariantCulture);
            else if (System.Text.RegularExpressions.Regex.IsMatch(t, @"^\d{1,3}[.,]\d{3}$"))
            {
                string whole = t.Substring(0, t.IndexOfAny(new[] { '.', ',' })), grouped = t.Replace(".", "").Replace(",", "");
                return suffix
                    ? "\"" + t + last + "\" could mean " + whole + "." + grouped.Substring(whole.Length) + last + " or " + grouped + last + "; write it without the separator."
                    : "\"" + t + "\" could mean " + whole + " or " + grouped + "; write it without the dot.";
            }
            else if (suffix && System.Text.RegularExpressions.Regex.IsMatch(t, @"^\d+[.,]\d+$"))
            {
                number = decimal.Parse(t.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
            }
            else return "must be a whole number (digits only, like 500000, 500,000, 500k or 1.5m).";

            decimal result;
            try { result = number * multiplier; } catch (OverflowException) { return "that number is too large."; }
            if (result != decimal.Truncate(result)) return "must be a whole number (" + t + last + " is not).";
            value = (double)result;
            return null;
        }
    }
}
