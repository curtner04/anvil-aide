using System;
using System.Collections.Generic;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace AnvilAide.Vision
{
    /// <summary>One word read by OCR, with its box in frame coordinates.</summary>
    public sealed class OcrWord
    {
        public OcrWord(string text, Rect rect) { Text = text; Rect = rect; }
        public readonly string Text;
        public readonly Rect Rect;
    }

    /// <summary>One line of text read by OCR. Rect is the union of its words in frame coordinates.</summary>
    public sealed class OcrLine
    {
        public OcrLine(string text, Rect rect, OcrWord[] words) { Text = text; Rect = rect; Words = words; }
        public readonly string Text;
        public readonly Rect Rect;
        public readonly OcrWord[] Words;
        public override string ToString() { return Text + " @" + Rect; }
    }

    /// <summary>How to prepare pixels before recognition. Windows OCR is trained on dark text on a light background.</summary>
    public enum OcrPreprocess
    {
        /// <summary>Use the pixels as they are.</summary>
        None,
        /// <summary>Invert every channel (light text on a dark panel becomes dark text on a light panel).</summary>
        Invert,
        /// <summary>
        /// Keep only near-white pixels as ink: white (outlined) game text on any background becomes black text on white.
        /// </summary>
        WhiteTextOnDark
    }

    /// <summary>Reads text from a region of a frame.</summary>
    public interface IOcr
    {
        /// <summary>Reads the region, enlarged by <paramref name="upscale"/> first (2 works well for the game's fonts).</summary>
        OcrLine[] Read(Frame f, Rect r, int upscale = 2);

        /// <summary>Same, with pixel preparation.</summary>
        OcrLine[] Read(Frame f, Rect r, int upscale, OcrPreprocess preprocess);
    }

    public sealed class OcrUnavailableException : Exception
    {
        public OcrUnavailableException(string message) : base(message) { }
    }

    /// <summary>Pixel preparation for OCR, kept separate so it can be tested without an OCR engine.</summary>
    public static class OcrImage
    {
        public static Frame Preprocess(Frame f, OcrPreprocess mode)
        {
            if (mode == OcrPreprocess.None) return f;
            var result = new Frame(f.Width, f.Height);
            byte[] src = f.Bgra, dst = result.Bgra;
            for (int i = 0; i < src.Length; i += 4)
            {
                byte v;
                if (mode == OcrPreprocess.Invert)
                {
                    dst[i] = (byte)(255 - src[i]); dst[i + 1] = (byte)(255 - src[i + 1]); dst[i + 2] = (byte)(255 - src[i + 2]);
                    continue;
                }
                // WhiteTextOnDark: ink strength from the dimmest channel (white has all three high), soft ramp 110..235.
                int min = Math.Min(src[i], Math.Min(src[i + 1], src[i + 2]));
                int ink = (min - 110) * 255 / 125;
                if (ink < 0) ink = 0; else if (ink > 255) ink = 255;
                v = (byte)(255 - ink);
                dst[i] = dst[i + 1] = dst[i + 2] = v;
            }
            return result;
        }

        /// <summary>Adds a border by repeating the edge pixels (OCR engines miss text that touches the image edge).</summary>
        public static Frame Pad(Frame f, int pad)
        {
            if (pad <= 0) return f;
            int w = f.Width + 2 * pad, h = f.Height + 2 * pad;
            var result = new Frame(w, h);
            for (int y = 0; y < h; y++)
            {
                int sy = Math.Min(f.Height - 1, Math.Max(0, y - pad));
                for (int x = 0; x < w; x++)
                {
                    int sx = Math.Min(f.Width - 1, Math.Max(0, x - pad));
                    Buffer.BlockCopy(f.Bgra, (sy * f.Width + sx) * 4, result.Bgra, (y * w + x) * 4, 4);
                }
            }
            return result;
        }
    }

    /// <summary>
    /// Windows.Media.Ocr through the WinRT projection (no downloads, 7-34 ms per crop on the test PC).
    /// The engine is created once, on first use. Calls are serialised by a lock, so the class is safe to share
    /// but runs one recognition at a time: the engine thread is expected to be the only caller.
    /// </summary>
    public sealed class WindowsOcr : IOcr
    {
        const int Padding = 6; // source pixels of border added around every crop

        /// <summary>
        /// Rewrites every recognised line before it is returned. Null (always, in the app) returns the text as read.
        /// The tests set it to translate the real player and clan names that the private captures show into the
        /// fictional names the repository uses (tests\PrivateNames.cs).
        /// </summary>
        public static Func<OcrLine, OcrLine> LineFilter;

        readonly object gate = new object();
        readonly string languageTag;
        OcrEngine engine;

        /// <param name="languageTag">BCP-47 tag of the recognition language; the user's profile languages are the fallback.</param>
        public WindowsOcr(string languageTag = "en-US")
        {
            this.languageTag = languageTag;
        }

        /// <summary>True when an engine can be created (a language pack with OCR support is installed).</summary>
        public static bool TryCreate(out WindowsOcr ocr, out string problem)
        {
            ocr = new WindowsOcr();
            try { ocr.EnsureEngine(); problem = null; return true; }
            catch (OcrUnavailableException ex) { problem = ex.Message; ocr = null; return false; }
        }

        void EnsureEngine()
        {
            lock (gate)
            {
                if (engine != null) return;
                OcrEngine created = null;
                try { created = OcrEngine.TryCreateFromLanguage(new Windows.Globalization.Language(languageTag)); }
                catch (Exception) { /* invalid tag: fall through to the profile languages */ }
                if (created == null) created = OcrEngine.TryCreateFromUserProfileLanguages();
                if (created == null)
                    throw new OcrUnavailableException("Windows text recognition is not available. Install an English language pack: Settings > Time & language > Language & region.");
                engine = created;
            }
        }

        public OcrLine[] Read(Frame f, Rect r, int upscale = 2)
        {
            return Read(f, r, upscale, OcrPreprocess.None);
        }

        public OcrLine[] Read(Frame f, Rect r, int upscale, OcrPreprocess preprocess)
        {
            Rect region = r.Intersect(f.Bounds);
            if (region.IsEmpty) throw new ArgumentOutOfRangeException("r", "The OCR region " + r + " is outside the frame.");
            EnsureEngine();
            if (upscale < 1) upscale = 1;

            lock (gate)
            {
                // Keep the enlarged image inside the engine's size limit.
                int max = (int)OcrEngine.MaxImageDimension;
                while (upscale > 1 && Math.Max(region.Width, region.Height) + 2 * Padding > max / upscale) upscale--;

                // Order matters: prepare on the original pixels, pad, then enlarge, so the enlarged edges stay clean.
                Frame prepared = OcrImage.Pad(OcrImage.Preprocess(f.Crop(region), preprocess), Padding).Scale(upscale);
                var lines = new List<OcrLine>();
                using (var bitmap = SoftwareBitmap.CreateCopyFromBuffer(prepared.Bgra.AsBuffer(), BitmapPixelFormat.Bgra8, prepared.Width, prepared.Height, BitmapAlphaMode.Premultiplied))
                {
                    OcrResult result = engine.RecognizeAsync(bitmap).AsTask().GetAwaiter().GetResult();
                    foreach (Windows.Media.Ocr.OcrLine line in result.Lines)
                    {
                        var words = new List<OcrWord>();
                        var union = new Rect(0, 0, 0, 0);
                        foreach (Windows.Media.Ocr.OcrWord word in line.Words)
                        {
                            // Boxes are in enlarged, padded crop pixels: undo the scale and padding, then add the crop origin.
                            var box = word.BoundingRect;
                            int x = region.X + (int)Math.Round(box.X / upscale) - Padding;
                            int y = region.Y + (int)Math.Round(box.Y / upscale) - Padding;
                            var rect = new Rect(x, y, Math.Max(1, (int)Math.Round(box.Width / upscale)), Math.Max(1, (int)Math.Round(box.Height / upscale)));
                            words.Add(new OcrWord(word.Text, rect));
                            union = union.Union(rect);
                        }
                        lines.Add(new OcrLine(line.Text, union, words.ToArray()));
                    }
                }
                var filter = LineFilter;
                if (filter != null) for (int i = 0; i < lines.Count; i++) lines[i] = filter(lines[i]);
                return lines.ToArray();
            }
        }
    }
}
