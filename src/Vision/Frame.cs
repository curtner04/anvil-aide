using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

namespace AnvilAide.Vision
{
    /// <summary>Thrown when a captured image cannot be used (not 9:16 portrait, corrupt header, ...). The message is user-facing.</summary>
    public sealed class UnsupportedFrameException : Exception
    {
        public UnsupportedFrameException(string message) : base(message) { }
    }

    /// <summary>A single-channel (luminance) image. Used by template matching and frame registration.</summary>
    public sealed class GreyImage
    {
        public readonly int Width, Height;
        public readonly byte[] Data;

        public GreyImage(int width, int height, byte[] data)
        {
            if (data.Length != width * height) throw new ArgumentException("Grey data length does not match the size.");
            Width = width; Height = height; Data = data;
        }

        public GreyImage(int width, int height) : this(width, height, new byte[width * height]) { }

        public byte this[int x, int y] { get { return Data[y * Width + x]; } set { Data[y * Width + x] = value; } }
    }

    /// <summary>
    /// A captured screen: 32-bit BGRA, row-major, no padding (stride = Width * 4), alpha always 255.
    /// After <see cref="Normalise"/> every portrait 9:16 capture is 1080x1920, the coordinate space SCREENS.md uses.
    /// Frames are treated as immutable once built; SetPx/Fill exist for building synthetic frames in tests and overlays.
    /// </summary>
    public sealed class Frame
    {
        public const int RefWidth = 1080;
        public const int RefHeight = 1920;

        public readonly int Width, Height;
        public readonly byte[] Bgra;

        public Frame(int width, int height)
        {
            if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException("width", "A frame needs a positive size.");
            Width = width; Height = height;
            Bgra = new byte[checked(width * height * 4)];
            for (int i = 3; i < Bgra.Length; i += 4) Bgra[i] = 255;
        }

        public Frame(int width, int height, byte[] bgra)
        {
            if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException("width", "A frame needs a positive size.");
            if (bgra == null || bgra.Length != checked(width * height * 4)) throw new ArgumentException("Pixel data does not match the frame size.");
            Width = width; Height = height; Bgra = bgra;
        }

        public Rect Bounds { get { return new Rect(0, 0, Width, Height); } }

        /// <summary>True for the 1080x1920 reference size.</summary>
        public bool IsReference { get { return Width == RefWidth && Height == RefHeight; } }

        // ---------------------------------------------------------------- loading

        public static Frame FromPng(string path)
        {
            return FromPngBytes(File.ReadAllBytes(path));
        }

        public static Frame FromPngBytes(byte[] png)
        {
            try
            {
                using (var stream = new MemoryStream(png))
                using (var bitmap = new Bitmap(stream))
                    return FromBitmap(bitmap);
            }
            catch (ArgumentException ex) { throw new UnsupportedFrameException("The screenshot is not a readable PNG image: " + ex.Message); }
        }

        public static Frame FromBitmap(Bitmap bitmap)
        {
            int w = bitmap.Width, h = bitmap.Height;
            var data = bitmap.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                var bgra = new byte[w * h * 4];
                for (int y = 0; y < h; y++)
                    Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), bgra, y * w * 4, w * 4);
                for (int i = 3; i < bgra.Length; i += 4) bgra[i] = 255;
                return new Frame(w, h, bgra);
            }
            finally { bitmap.UnlockBits(data); }
        }

        /// <summary>Wraps tightly packed RGBA bytes (alpha is ignored and set opaque).</summary>
        public static Frame FromRgba(byte[] rgba, int offset, int width, int height)
        {
            int count = width * height;
            if (offset < 0 || rgba.Length - offset < count * 4) throw new ArgumentException("Pixel data is shorter than the frame size.");
            var bgra = new byte[count * 4];
            for (int i = 0, s = offset; i < bgra.Length; i += 4, s += 4)
            {
                bgra[i] = rgba[s + 2];
                bgra[i + 1] = rgba[s + 1];
                bgra[i + 2] = rgba[s];
                bgra[i + 3] = 255;
            }
            return new Frame(width, height, bgra);
        }

        /// <summary>
        /// Reads the output of `adb exec-out screencap` (no -p): a header of little-endian ints
        /// (width, height, format[, colour space]) followed by width*height*4 bytes of pixels.
        /// Android 9 writes a 12-byte header, Android 10+ a 16-byte one. Format 1/2 are RGBA/RGBX, 5 is BGRA.
        /// </summary>
        public static Frame FromRaw(byte[] raw)
        {
            int w, h, format, headerLength;
            string error;
            if (!TryParseRawHeader(raw, out w, out h, out format, out headerLength, out error))
                throw new UnsupportedFrameException(error);
            if (format == 5)
            {
                var bgra = new byte[w * h * 4];
                Buffer.BlockCopy(raw, headerLength, bgra, 0, bgra.Length);
                for (int i = 3; i < bgra.Length; i += 4) bgra[i] = 255;
                return new Frame(w, h, bgra);
            }
            return FromRgba(raw, headerLength, w, h);
        }

        public static bool TryParseRawHeader(byte[] raw, out int width, out int height, out int format, out int headerLength, out string error)
        {
            width = height = format = headerLength = 0;
            error = null;
            if (raw == null || raw.Length < 12) { error = "The screen capture is empty or truncated."; return false; }
            width = BitConverter.ToInt32(raw, 0);
            height = BitConverter.ToInt32(raw, 4);
            format = BitConverter.ToInt32(raw, 8);
            if (width < 16 || height < 16 || width > 8192 || height > 8192)
            {
                error = "The screen capture header is invalid (" + width + "x" + height + ").";
                return false;
            }
            if (format != 1 && format != 2 && format != 5)
            {
                error = "The screen capture uses an unsupported pixel format (" + format + ").";
                return false;
            }
            long pixels = (long)width * height * 4;
            long extra = raw.Length - pixels;
            if (extra != 12 && extra != 16)
            {
                error = "The screen capture size does not match its header (" + raw.Length + " bytes for " + width + "x" + height + ").";
                return false;
            }
            headerLength = (int)extra;
            return true;
        }

        // ---------------------------------------------------------------- pixels

        /// <summary>The pixel at (x, y). Reads outside the frame return black so edge sampling never throws.</summary>
        public (byte r, byte g, byte b) Px(int x, int y)
        {
            if (x < 0 || y < 0 || x >= Width || y >= Height) return (0, 0, 0);
            int i = (y * Width + x) * 4;
            return (Bgra[i + 2], Bgra[i + 1], Bgra[i]);
        }

        public void SetPx(int x, int y, byte r, byte g, byte b)
        {
            if (x < 0 || y < 0 || x >= Width || y >= Height) return;
            int i = (y * Width + x) * 4;
            Bgra[i] = b; Bgra[i + 1] = g; Bgra[i + 2] = r; Bgra[i + 3] = 255;
        }

        public void Fill(Rect rect, byte r, byte g, byte b)
        {
            Rect clip = rect.Intersect(Bounds);
            for (int y = clip.Y; y < clip.Bottom; y++)
                for (int x = clip.X; x < clip.Right; x++)
                    SetPx(x, y, r, g, b);
        }

        /// <summary>Luminance of the whole frame.</summary>
        public GreyImage ToGrey()
        {
            return ToGrey(Bounds);
        }

        /// <summary>Luminance (0.11 B + 0.59 G + 0.30 R, integer maths) of a region; coordinates in the result are region-local.</summary>
        public GreyImage ToGrey(Rect region)
        {
            Rect r = region.Intersect(Bounds);
            if (r.IsEmpty) throw new ArgumentOutOfRangeException("region", "The region " + region + " is outside the " + Width + "x" + Height + " frame.");
            var grey = new GreyImage(r.Width, r.Height);
            for (int y = 0; y < r.Height; y++)
            {
                int s = ((r.Y + y) * Width + r.X) * 4;
                int d = y * r.Width;
                for (int x = 0; x < r.Width; x++, s += 4)
                    grey.Data[d + x] = (byte)((Bgra[s] * 29 + Bgra[s + 1] * 150 + Bgra[s + 2] * 77) >> 8);
            }
            return grey;
        }

        // ---------------------------------------------------------------- geometry

        /// <summary>Copies a region. The rectangle is clipped to the frame; a rectangle fully outside throws.</summary>
        public Frame Crop(Rect rect)
        {
            Rect r = rect.Intersect(Bounds);
            if (r.IsEmpty) throw new ArgumentOutOfRangeException("rect", "The region " + rect + " is outside the " + Width + "x" + Height + " frame.");
            var result = new Frame(r.Width, r.Height);
            for (int y = 0; y < r.Height; y++)
                Buffer.BlockCopy(Bgra, ((r.Y + y) * Width + r.X) * 4, result.Bgra, y * r.Width * 4, r.Width * 4);
            return result;
        }

        /// <summary>Enlarges the frame by a whole factor (bilinear). Used to help OCR on small text.</summary>
        public Frame Scale(int factor)
        {
            if (factor < 1) throw new ArgumentOutOfRangeException("factor");
            return factor == 1 ? this : Resize(Width * factor, Height * factor);
        }

        /// <summary>Resamples to another size: area average when shrinking both ways, bilinear otherwise.</summary>
        public Frame Resize(int newWidth, int newHeight)
        {
            if (newWidth == Width && newHeight == Height) return this;
            return newWidth < Width && newHeight < Height ? ResizeArea(newWidth, newHeight) : ResizeBilinear(newWidth, newHeight);
        }

        Frame ResizeBilinear(int nw, int nh)
        {
            var result = new Frame(nw, nh);
            // Per-column source index and 8-bit fraction, computed once.
            var x0 = new int[nw]; var x1 = new int[nw]; var fx = new int[nw];
            for (int x = 0; x < nw; x++)
            {
                double sx = (x + 0.5) * Width / nw - 0.5;
                if (sx < 0) sx = 0;
                int i0 = (int)sx;
                if (i0 > Width - 1) i0 = Width - 1;
                x0[x] = i0; x1[x] = Math.Min(i0 + 1, Width - 1); fx[x] = (int)((sx - i0) * 256);
            }
            for (int y = 0; y < nh; y++)
            {
                double sy = (y + 0.5) * Height / nh - 0.5;
                if (sy < 0) sy = 0;
                int y0 = (int)sy;
                if (y0 > Height - 1) y0 = Height - 1;
                int y1 = Math.Min(y0 + 1, Height - 1), fy = (int)((sy - y0) * 256);
                int rowA = y0 * Width * 4, rowB = y1 * Width * 4, d = y * nw * 4;
                for (int x = 0; x < nw; x++, d += 4)
                {
                    int a = rowA + x0[x] * 4, b = rowA + x1[x] * 4, c = rowB + x0[x] * 4, e = rowB + x1[x] * 4, f = fx[x];
                    for (int ch = 0; ch < 3; ch++)
                    {
                        int top = Bgra[a + ch] * (256 - f) + Bgra[b + ch] * f;
                        int bottom = Bgra[c + ch] * (256 - f) + Bgra[e + ch] * f;
                        result.Bgra[d + ch] = (byte)((top * (256 - fy) + bottom * fy) >> 16);
                    }
                    result.Bgra[d + 3] = 255;
                }
            }
            return result;
        }

        Frame ResizeArea(int nw, int nh)
        {
            var result = new Frame(nw, nh);
            for (int y = 0; y < nh; y++)
            {
                int sy0 = (int)((long)y * Height / nh), sy1 = Math.Max(sy0 + 1, (int)((long)(y + 1) * Height / nh));
                for (int x = 0; x < nw; x++)
                {
                    int sx0 = (int)((long)x * Width / nw), sx1 = Math.Max(sx0 + 1, (int)((long)(x + 1) * Width / nw));
                    int b = 0, g = 0, r = 0, n = 0;
                    for (int sy = sy0; sy < sy1; sy++)
                    {
                        int i = (sy * Width + sx0) * 4;
                        for (int sx = sx0; sx < sx1; sx++, i += 4) { b += Bgra[i]; g += Bgra[i + 1]; r += Bgra[i + 2]; n++; }
                    }
                    int d = (y * nw + x) * 4;
                    result.Bgra[d] = (byte)(b / n); result.Bgra[d + 1] = (byte)(g / n); result.Bgra[d + 2] = (byte)(r / n);
                }
            }
            return result;
        }

        // ---------------------------------------------------------------- normalising

        /// <summary>True when the width:height ratio is 9:16 (within 1%).</summary>
        public bool IsPortrait916
        {
            get { return Width >= 270 && Math.Abs((double)Width / Height - 9.0 / 16.0) < 0.01; }
        }

        /// <summary>
        /// Scales a portrait 9:16 frame to 1080x1920. Returns false for any other shape (for example the
        /// 1920x1080 BlueStacks launcher or Google Play page), leaving <paramref name="normalised"/> null.
        /// </summary>
        public bool TryNormalise(out Frame normalised)
        {
            normalised = null;
            if (IsReference) { normalised = this; return true; }
            if (!IsPortrait916) return false;
            normalised = Resize(RefWidth, RefHeight);
            return true;
        }

        /// <summary>Like <see cref="TryNormalise"/> but throws <see cref="UnsupportedFrameException"/> with a setup hint.</summary>
        public Frame Normalise()
        {
            Frame result;
            if (TryNormalise(out result)) return result;
            string hint = Width > Height
                ? "That is a landscape frame: the BlueStacks launcher or the Google Play page is showing, not the game. Open Forge Master in portrait."
                : "Anvil Aide needs a portrait 9:16 screen (for example 1080x1920 or 720x1280). Change the instance's resolution in BlueStacks.";
            throw new UnsupportedFrameException("Unsupported screen shape " + Width + "x" + Height + ". " + hint);
        }

        // ---------------------------------------------------------------- saving

        public Bitmap ToBitmap()
        {
            var bitmap = new Bitmap(Width, Height, PixelFormat.Format32bppArgb);
            var data = bitmap.LockBits(new Rectangle(0, 0, Width, Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            try
            {
                for (int y = 0; y < Height; y++)
                    Marshal.Copy(Bgra, y * Width * 4, IntPtr.Add(data.Scan0, y * data.Stride), Width * 4);
            }
            finally { bitmap.UnlockBits(data); }
            return bitmap;
        }

        public void SavePng(string path)
        {
            string directory = Path.GetDirectoryName(Path.GetFullPath(path));
            Directory.CreateDirectory(directory);
            using (var bitmap = ToBitmap()) bitmap.Save(path, ImageFormat.Png);
        }
    }
}
