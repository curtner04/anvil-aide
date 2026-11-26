using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using AnvilAide.Vision;

/// <summary>
/// The tests are written against fictional player, clan and server names, but the live game captures they read
/// (research\captures, local only, never committed) show the real ones. This translates what Windows OCR reads
/// from those captures into the fictional names, the same way the names were replaced in the source, so the
/// capture tests see exactly what they expect.
///
/// The map lives in research\private-names.json next to the captures, so no real name is ever committed.
/// Without that file (a clone without the captures) nothing is installed and OCR text is left as read.
/// </summary>
static class PrivateNames
{
    sealed class Pair
    {
        public string Real, Fake;
        public Regex Pattern;
    }

    static readonly List<Pair> names = new List<Pair>();      // whole names, case-insensitive, not inside a longer word
    static readonly List<Pair> substrings = new List<Pair>(); // replaced anywhere, case-insensitive
    static readonly List<Pair> tags = new List<Pair>();       // clan tags, case-sensitive, an OCR "I" or "J" may follow
    static readonly List<Pair> words = new List<Pair>();      // whole words, case-sensitive
    static readonly List<Pair> servers = new List<Pair>();    // the number after "Server"
    static readonly Regex Token = new Regex(@"[^\s\[\]\(\)\{\}"",:;|]+", RegexOptions.Compiled);

    /// <summary>Loads the map and sets <see cref="WindowsOcr.LineFilter"/>. Returns false when the map is not there.</summary>
    public static bool Install(string project)
    {
        string path = Path.Combine(project, "research", "private-names.json");
        if (!File.Exists(path)) return false;
        var root = (Dictionary<string, object>)new JavaScriptSerializer().DeserializeObject(File.ReadAllText(path));
        Load(root, "names", names, p => new Regex(@"(?<![A-Za-z0-9])" + Regex.Escape(p.Real) + @"(?![A-Za-z0-9])", RegexOptions.IgnoreCase));
        Load(root, "substrings", substrings, p => new Regex(Regex.Escape(p.Real), RegexOptions.IgnoreCase));
        Load(root, "tags", tags, p => new Regex(@"\b" + Regex.Escape(p.Real) + @"([IJ]?)\b"));
        Load(root, "words", words, p => new Regex(@"\b" + Regex.Escape(p.Real) + @"\b"));
        Load(root, "servers", servers, p => new Regex(@"\bServer( ==? | )" + Regex.Escape(p.Real) + @"\b"));
        WindowsOcr.LineFilter = Translate;
        return true;
    }

    static void Load(Dictionary<string, object> root, string key, List<Pair> into, Func<Pair, Regex> pattern)
    {
        object list;
        if (!root.TryGetValue(key, out list)) return;
        foreach (object item in (object[])list)
        {
            var pair = (object[])item;
            var p = new Pair { Real = (string)pair[0], Fake = (string)pair[1] };
            if (p.Real.Length != p.Fake.Length) throw new InvalidDataException("private-names.json: " + key + " pair lengths differ");
            p.Pattern = pattern(p);
            into.Add(p);
        }
    }

    static OcrLine Translate(OcrLine line)
    {
        var mapped = new OcrWord[line.Words.Length];
        for (int i = 0; i < mapped.Length; i++)
        {
            string text = Map(line.Words[i].Text);
            // "Server" and "46" are separate words.
            if (i > 0 && string.Equals(line.Words[i - 1].Text, "Server", StringComparison.Ordinal))
                foreach (Pair s in servers) if (text == s.Real) text = s.Fake;
            mapped[i] = new OcrWord(text, line.Words[i].Rect);
        }
        return new OcrLine(Map(line.Text), line.Rect, mapped);
    }

    /// <summary>The same replacements, in the same order, as the ones applied to the source; then OCR slips of the names.</summary>
    public static string Map(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;
        foreach (Pair p in names) text = p.Pattern.Replace(text, m => Shape(m.Value, p.Fake));
        foreach (Pair p in substrings) text = p.Pattern.Replace(text, m => Shape(m.Value, p.Fake));
        foreach (Pair p in tags) text = p.Pattern.Replace(text, m => p.Fake + m.Groups[1].Value);
        foreach (Pair p in words) text = p.Pattern.Replace(text, p.Fake);
        foreach (Pair p in servers) text = p.Pattern.Replace(text, m => "Server" + m.Groups[1].Value + p.Fake);
        return Token.Replace(text, m => Slip(m.Value));
    }

    /// <summary>fake with the letter case of matched, character by character.</summary>
    static string Shape(string matched, string fake)
    {
        var sb = new StringBuilder(fake.Length);
        for (int i = 0; i < fake.Length; i++)
        {
            char o = matched[i], f = fake[i];
            sb.Append(char.IsLetter(o) ? (char.IsUpper(o) ? char.ToUpperInvariant(f) : char.ToLowerInvariant(f)) : f);
        }
        return sb.ToString();
    }

    /// <summary>
    /// An OCR slip of a real name (a q for a g, an ampersand for a 6, a name cut short) gets the fictional letters where it
    /// agrees with the real name and keeps its own where it does not, so the app's name snapping sees the same slip.
    /// </summary>
    static string Slip(string token)
    {
        if (token.Length < 6) return token;
        foreach (Pair p in names)
        {
            string real = p.Real;
            bool sameLength = token.Length == real.Length;
            bool cutShort = token.Length >= 8 && token.Length < real.Length && real.StartsWith(token, StringComparison.OrdinalIgnoreCase);
            if (!sameLength && !cutShort) continue;
            int misses = 0;
            for (int i = 0; i < token.Length; i++) if (char.ToLowerInvariant(token[i]) != char.ToLowerInvariant(real[i])) misses++;
            int allowed = cutShort ? 0 : (real.Length >= 10 ? 2 : 1);
            if (misses == 0 && sameLength) continue; // exact names were handled already (this one sits inside a longer word)
            if (misses > allowed) continue;
            var sb = new StringBuilder(token.Length);
            for (int i = 0; i < token.Length; i++)
            {
                char t = token[i];
                if (char.ToLowerInvariant(t) != char.ToLowerInvariant(real[i])) { sb.Append(t); continue; }
                char f = p.Fake[i];
                sb.Append(char.IsLetter(t) ? (char.IsUpper(t) ? char.ToUpperInvariant(f) : char.ToLowerInvariant(f)) : f);
            }
            return sb.ToString();
        }
        return token;
    }
}
