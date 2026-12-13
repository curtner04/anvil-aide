using System;
using AnvilAide.Vision;

namespace AnvilAide.Device
{
    /// <summary>Thrown when the device cannot be reached or refuses a request. The message is user-facing.</summary>
    public sealed class DeviceException : Exception
    {
        public DeviceException(string message) : base(message) { }
    }

    /// <summary>
    /// The emulator as the rest of the app sees it. Coordinates are always in the 1080x1920 reference space
    /// (SCREENS.md); an implementation scales them to the real screen. Only <c>Game.SafeInput</c> (a later wave)
    /// may call the input methods: nothing else is allowed to tap, swipe or send keys.
    /// </summary>
    public interface IDevice
    {
        /// <summary>
        /// Captures the screen. A portrait 9:16 capture is returned scaled to 1080x1920. Any other shape (for
        /// example the 1920x1080 BlueStacks launcher) is returned as captured, with <c>IsReference == false</c>,
        /// so callers can recognise it; never tap on such a frame.
        /// </summary>
        Frame Capture();

        void Tap(int x, int y);
        void Swipe(int x1, int y1, int x2, int y2, int ms);
        void Key(int code);

        /// <summary>Runs a command in the device shell and returns its output.</summary>
        string Shell(string cmd);

        /// <summary>True when the Forge Master activity has input focus.</summary>
        bool IsGameForeground();

        /// <summary>
        /// The Android package that has input focus ("com.hariwn.legendofcivilizations", BlueStacks' launcher "com.uncube.launcher3", another
        /// app), or null when it cannot be told (no focus line, an app error dialog, a transition). A READ like <see cref="IsGameForeground"/>:
        /// no input. Throws <see cref="DeviceException"/> when the device cannot be reached.
        /// </summary>
        string ForegroundPackage();

        /// <summary>Starts the game (like tapping its launcher icon).</summary>
        void LaunchGame();

        /// <summary>Closes the game (`am force-stop`, like the game crashing): an undecided forged item stays waiting on the anvil. Only SafeInput.RestartGame calls it.</summary>
        void StopGame();
    }

}
