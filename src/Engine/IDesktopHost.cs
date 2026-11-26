using System;
using System.Collections.Generic;
using AnvilAide.Core;
using AnvilAide.Device;
using AnvilAide.Remote;
using AnvilAide.Tasks;

namespace AnvilAide.Engine
{
    // =====================================================================================================
    // Wave 3 contract (2026-11-05) between the Engine (implements) and the App's WPF window (consumes).
    // The desktop window is a richer client of the same host the phone uses: everything the phone can do
    // goes through IRemoteHost (GetStatus / Execute(RemoteCommands...) / ManualTap / reports), and the
    // desktop adds settings editing, the knowledge objects and phone pairing. Keep names stable; add freely.
    // =====================================================================================================

    /// <summary>The app's view of the engine. Thread-safe; nothing here blocks for long or touches the device directly.</summary>
    public interface IDesktopHost : IRemoteHost, IDisposable
    {
        /// <summary>Raised (on an engine/worker thread, at most ~4×/s) whenever status, knowledge, settings or the log
        /// changed. The UI marshals to its dispatcher and re-reads what it shows.</summary>
        event Action Changed;

        /// <summary>A deep copy of the current settings (including <see cref="Settings.Automation"/>).</summary>
        Settings GetSettings();

        /// <summary>Validates (Normalize), saves settings.json atomically and applies the change: an instance/adb change
        /// reconnects; automation changes take effect at the next task; guards are re-derived from the options.</summary>
        CommandResult SaveSettings(Settings settings);

        /// <summary>Everything tasks learned (eggs, research, own card, PvP scan, gear compare, clan, tree maps).</summary>
        Knowledge Knowledge { get; }

        /// <summary>Phone access (pairing PIN, LAN URLs, paired devices). Never null; may be stopped
        /// (see RemoteService.LastError and RemoteOptions.Enabled).</summary>
        RemoteService Remote { get; }

        /// <summary>True while a round or task is running (or a manual tap is being verified). The Restart button waits
        /// for this to clear (idle guard) before relaunching.</summary>
        bool IsBusy { get; }

        /// <summary>Asks the engine to finish the current task and stop starting new ones (used before Restart/exit).
        /// Returns true when idle within <paramref name="wait"/>.</summary>
        bool StopAndWait(TimeSpan wait);

        /// <summary>Runs the foundation connection check (BlueStacks found, instance, ADB port, capture, portrait frame,
        /// OCR) without sending any input. May take a few seconds; call off the UI thread.</summary>
        ConnectionReport CheckConnection();

        /// <summary>BlueStacks instances found on this PC (id, display name, adb port, running) for first-run setup.</summary>
        IList<InstanceChoice> ListInstances();

        /// <summary>
        /// Posts the clan activity report (the Clan tab's table) to the clan report webhook now, off the calling thread (0.3.11). Desktop only:
        /// the phone has no such command. Refused without a Discord webhook, without a scan, or within a minute of the last post.
        /// </summary>
        CommandResult PostClanReport();

        /// <summary>
        /// "Equip these pets" (0.4.0): queues a Pets run that may change the equipped pets to the recommended three once, even with Auto equip off. Refused when the
        /// Pets task is off, while the owner is playing, or when there is no recommendation that differs from what is worn.
        /// </summary>
        CommandResult EquipPets();

        /// <summary>
        /// "Equip this mount" (0.5.0): queues a Mounts run that may change the equipped mount to the recommended one once, even with Auto equip off. Refused when
        /// the Mounts task is off, while the owner is playing, or when there is no recommendation that differs from what is ridden.
        /// </summary>
        CommandResult EquipMount();

        /// <summary>
        /// "Which did you keep?" on the Gear page (0.4.1): the owner tells which of the last compared items he kept. Keeping the new one recalculates the own stat
        /// card from the comparison (an estimate until My stats reads it again; see <see cref="BattleGear.MarkKept"/>). Changes no game state.
        /// </summary>
        CommandResult MarkGearKept(bool keptNew);
    }

    public sealed class InstanceChoice
    {
        public string Id { get; set; }
        public string DisplayName { get; set; }
        public int AdbPort { get; set; }
        public bool AdbEnabled { get; set; }
        public bool Running { get; set; }
        /// <summary>The game package is installed in this instance (when it can be told without starting it; null = unknown).</summary>
        public bool? HasGame { get; set; }
    }
}
