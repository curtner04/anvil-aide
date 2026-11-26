using System;
using System.Threading;
using AnvilAide.Game;
using AnvilAide.Tree;
using AnvilAide.Vision;

namespace AnvilAide.Tasks
{
    /// <summary>Thrown by <see cref="SafeTreeDriver.Drag"/> when a drag was refused (or only recorded in a dry run): the tree cannot be scrolled, so the navigator must stop.</summary>
    public sealed class TreeDriverStopException : Exception
    {
        public TreeDriverStopException(InputResult result, string message) : base(message) { Result = result; }
        public InputResult Result { get; private set; }
        public bool DryRun { get { return Result != null && Result.Ok && !Result.Sent; } }
    }

    /// <summary>
    /// The tech tree wave's <see cref="ITreeDriver"/> on top of <see cref="SafeInput"/>: every drag runs in the TechTree scroll corridor
    /// (x about 930, clear of the nodes) and every node tap is a verified catalog target on the TechTree screen, so the forbidden zones,
    /// the gem detector and the screen check apply to everything the tree code does.
    /// </summary>
    public sealed class SafeTreeDriver : ITreeDriver
    {
        readonly SafeInput input;
        readonly string task;
        readonly Action<int> sleep;
        readonly CancellationToken cancel;

        /// <param name="task">The task name handed to SafeInput (gem-refusal escalation is per task).</param>
        /// <param name="sleep">Waits after a drag (milliseconds); null does not wait. The adb swipe call itself returns when the finger lifted.</param>
        /// <param name="cancel">The round's token: once it is cancelled (Pause, Stop) every capture, drag and tap throws <see cref="OperationCanceledException"/>, so a survey stops at once.</param>
        public SafeTreeDriver(SafeInput input, string task, Action<int> sleep = null, CancellationToken cancel = default(CancellationToken))
        {
            if (input == null) throw new ArgumentNullException("input");
            this.input = input; this.task = task; this.sleep = sleep; this.cancel = cancel;
        }

        public int Drags { get; private set; }
        public int Taps { get; private set; }
        /// <summary>The result of the latest <see cref="TapNode"/> (null before the first tap). TreeNavigator.Tap cannot report a refusal, so the caller checks this.</summary>
        public InputResult LastTap { get; private set; }
        public InputResult LastDrag { get; private set; }

        public Frame Capture()
        {
            cancel.ThrowIfCancellationRequested();
            Frame f = input.Capture();
            Frame normalised;
            return f != null && f.TryNormalise(out normalised) ? normalised : f;
        }

        public void Drag(int fromY, int toY, int ms)
        {
            cancel.ThrowIfCancellationRequested();
            InputResult r = input.DragCorridor(Catalog.TechTree.Scroll, toY - fromY, ms, ScreenId.TechTree, task, fromY);
            LastDrag = r;
            Drags++;
            if (!r.Ok) throw new TreeDriverStopException(r, "the tree drag was refused: " + r.Reason);
            // A dry run records the drag but the tree does not move: measuring it would "find" the top of the tree wherever it is.
            if (!r.Sent) throw new TreeDriverStopException(r, "dry run: the tree was not scrolled");
            if (sleep != null) sleep(60);
            cancel.ThrowIfCancellationRequested();
        }

        public void TapNode(int x, int y)
        {
            cancel.ThrowIfCancellationRequested();
            Taps++;
            LastTap = input.Tap(Catalog.TechTree.Node(x, y), ScreenId.TechTree, task);
        }
    }
}
