using AnvilAide.Vision;

namespace AnvilAide.Tree
{
    /// <summary>
    /// What the tech tree navigation needs from the outside. The integration wave implements it on top of
    /// <c>Game.SafeInput</c> (so every tap and drag is checked against the forbidden zones); tests implement it with a fake tree view.
    /// All coordinates are in the 1080x1920 reference frame.
    /// </summary>
    public interface ITreeDriver
    {
        /// <summary>Captures the current screen (normalised to 1080x1920).</summary>
        Frame Capture();

        /// <summary>
        /// Drags a finger along the empty corridor (x = <see cref="TreeGeometry.CorridorX"/>) from <paramref name="fromY"/> to
        /// <paramref name="toY"/> in <paramref name="ms"/> milliseconds. Dragging UP (fromY greater than toY) moves the tree content up,
        /// that is, scrolls towards the bottom of the tree. The call returns after the finger lifted; the content may still glide
        /// (the tracker waits until two captures are identical).
        /// </summary>
        void Drag(int fromY, int toY, int ms);

        /// <summary>Taps the node whose circle centre was measured at (x, y) on the current screen. Never called for a point outside the safe band.</summary>
        void TapNode(int x, int y);
    }
}
