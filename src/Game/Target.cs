using System;
using System.Collections.Generic;
using AnvilAide.Vision;

namespace AnvilAide.Game
{
    /// <summary>
    /// A named place the app may tap: the only thing task code can hand to <see cref="SafeInput"/>. A target belongs to one or more
    /// screens, has a rectangle (the tap lands in its centre unless <see cref="TapX"/>/<see cref="TapY"/> say otherwise) and a
    /// verifier that must pass on a FRESH frame right before the tap.
    /// </summary>
    public sealed class Target
    {
        public Target(string name, ScreenId[] screens, Rect rect, Func<FrameFacts, string> verifier, string guard = null, string note = null, bool artwork = false)
        {
            Name = name; Screens = screens; Rect = rect; Verifier = verifier; Guard = guard; Note = note ?? ""; Artwork = artwork;
            TapX = rect.CenterX; TapY = rect.CenterY;
        }

        public string Name { get; private set; }
        public ScreenId[] Screens { get; private set; }
        public Rect Rect { get; private set; }
        public int TapX { get; private set; }
        public int TapY { get; private set; }

        /// <summary>Returns null when the target is what it claims to be on this frame, otherwise the reason it is not.</summary>
        public Func<FrameFacts, string> Verifier { get; private set; }

        /// <summary>
        /// When set, the tap spends something other than gems (a PvP ticket, a hammer, a fairy change) and SafeInput refuses it
        /// until that guard is enabled with <see cref="SafeInput.EnableGuard"/>. Guards never include gems: there is no such guard.
        /// </summary>
        public string Guard { get; private set; }

        public string Note { get; private set; }

        /// <summary>The rectangle shows user artwork (an avatar), so a few pink-ish pixels are not a gem mark.</summary>
        public bool Artwork { get; private set; }

        public bool BelongsTo(ScreenId screen)
        {
            foreach (ScreenId s in Screens) if (s == screen) return true;
            return false;
        }

        /// <summary>A copy at another position (for rows and tree nodes that share one definition).</summary>
        public Target At(string name, Rect rect, Func<FrameFacts, string> verifier = null)
        {
            return new Target(name, Screens, rect, verifier ?? Verifier, Guard, Note, Artwork);
        }

        public override string ToString() { return Name; }
    }

    /// <summary>A rectangle where a tap is never allowed on a screen.</summary>
    public sealed class Zone
    {
        public Zone(string name, Rect rect, string why, Func<FrameFacts, bool> when = null, string dragCorridor = null) { Name = name; Rect = rect; Why = why; When = when; DragCorridor = dragCorridor; }
        /// <summary>Null: nothing may start or cross here. Otherwise the name of the one <see cref="Corridor"/> whose slow DRAG may pass through this zone; taps stay forbidden (text rows).</summary>
        public string DragCorridor { get; private set; }
        public string Name { get; private set; }
        public Rect Rect { get; private set; }
        public string Why { get; private set; }
        /// <summary>
        /// Null: the zone always applies on its screen. Otherwise it applies only while this returns true for the fresh frame (a screen whose
        /// buttons move with its state, such as the tech panel of a node that researches itself).
        /// </summary>
        public Func<FrameFacts, bool> When { get; private set; }
        public override string ToString() { return Name + " " + Rect; }
    }

    /// <summary>A strip where a drag is allowed (the empty margin of a scrolling list or tree).</summary>
    public sealed class Corridor
    {
        public Corridor(string name, ScreenId[] screens, Rect rect, string note = null, int minDragMs = 0)
        {
            Name = name; Screens = screens; Rect = rect; Note = note ?? ""; MinDragMs = minDragMs;
        }

        public string Name { get; private set; }
        public ScreenId[] Screens { get; private set; }
        public Rect Rect { get; private set; }
        public string Note { get; private set; }
        /// <summary>The shortest drag (ms) allowed here; 0 = no minimum. A corridor over text rows is only dragged slowly, so it can never be taken for a tap.</summary>
        public int MinDragMs { get; private set; }

        public bool BelongsTo(ScreenId screen)
        {
            foreach (ScreenId s in Screens) if (s == screen) return true;
            return false;
        }

        public override string ToString() { return Name + " " + Rect; }
    }
}
