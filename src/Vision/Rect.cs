using System;

namespace AnvilAide.Vision
{
    /// <summary>An integer rectangle in frame pixels. Right and Bottom are exclusive.</summary>
    public struct Rect : IEquatable<Rect>
    {
        public readonly int X, Y, Width, Height;

        public Rect(int x, int y, int width, int height)
        {
            X = x; Y = y; Width = width; Height = height;
        }

        /// <summary>Builds a rectangle from edges (right and bottom exclusive).</summary>
        public static Rect FromEdges(int left, int top, int right, int bottom)
        {
            return new Rect(left, top, right - left, bottom - top);
        }

        public int Right { get { return X + Width; } }
        public int Bottom { get { return Y + Height; } }
        public int CenterX { get { return X + Width / 2; } }
        public int CenterY { get { return Y + Height / 2; } }
        public bool IsEmpty { get { return Width <= 0 || Height <= 0; } }
        public int Area { get { return IsEmpty ? 0 : Width * Height; } }

        public bool Contains(int x, int y)
        {
            return x >= X && y >= Y && x < Right && y < Bottom;
        }

        public Rect Intersect(Rect other)
        {
            int l = Math.Max(X, other.X), t = Math.Max(Y, other.Y);
            int r = Math.Min(Right, other.Right), b = Math.Min(Bottom, other.Bottom);
            return r <= l || b <= t ? new Rect(l, t, 0, 0) : new Rect(l, t, r - l, b - t);
        }

        public bool Intersects(Rect other)
        {
            return !Intersect(other).IsEmpty;
        }

        public Rect Union(Rect other)
        {
            if (IsEmpty) return other;
            if (other.IsEmpty) return this;
            return FromEdges(Math.Min(X, other.X), Math.Min(Y, other.Y), Math.Max(Right, other.Right), Math.Max(Bottom, other.Bottom));
        }

        /// <summary>Grows (or, when negative, shrinks) the rectangle by <paramref name="margin"/> on every side.</summary>
        public Rect Inflate(int margin)
        {
            return new Rect(X - margin, Y - margin, Width + 2 * margin, Height + 2 * margin);
        }

        public Rect Offset(int dx, int dy)
        {
            return new Rect(X + dx, Y + dy, Width, Height);
        }

        public bool Equals(Rect other)
        {
            return X == other.X && Y == other.Y && Width == other.Width && Height == other.Height;
        }

        public override bool Equals(object obj)
        {
            return obj is Rect && Equals((Rect)obj);
        }

        public override int GetHashCode()
        {
            unchecked { return ((X * 397 ^ Y) * 397 ^ Width) * 397 ^ Height; }
        }

        public static bool operator ==(Rect a, Rect b) { return a.Equals(b); }
        public static bool operator !=(Rect a, Rect b) { return !a.Equals(b); }

        public override string ToString()
        {
            return "[" + X + "," + Y + " " + Width + "x" + Height + "]";
        }
    }
}
