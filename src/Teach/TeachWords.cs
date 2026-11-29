using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using AnvilAide.Vision;

namespace AnvilAide.Teach
{
    /// <summary>
    /// Words that keep a taught tap out (0.6.0, ported from Bastion Aide's TeachWords and made stricter for Forge Master): anything about buying,
    /// spending, prices, gems, packs or offers, the game's spending buttons (Skip, Speed up, Summon, Upgrade, Slot, Cancel, Yes, Confirm), chat,
    /// a currency sign, or a number next to a currency word. Used only to REFUSE: a clean result never makes a tap allowed by itself.
    /// </summary>
    public static class TeachWords
    {
        static readonly string[] Refused = { "buy", "buying", "bought", "purchase", "purchases", "purchased", "spend", "spending", "spent", "cost", "costs",
            "price", "prices", "pay", "paying", "paid", "payment", "gem", "gems", "diamond", "diamonds", "pack", "packs", "bundle", "bundles",
            "offer", "offers", "sale", "discount", "deal", "deals", "store", "shop", "recharge", "topup", "vip", "premium", "subscribe", "subscription",
            "refund", "money", "cash", "usd",
            // Forge Master's own spending and risky buttons (AGENTS.md): Skip and Speed up spend gems, Summon spends keys, Upgrade spends material,
            // Slot +1 costs 200 gems, research Cancel throws progress away, Yes / Confirm accept an unknown question, chat sends messages.
            "skip", "speed", "speedup", "summon", "upgrade", "slot", "cancel", "yes", "confirm", "chat", "send", "unlock", "reroll", "reset",
            "exchange", "trade", "sell", "delete", "remove", "leave", "kick", "promote", "demote" };
        static readonly string[] Currency = { "gem", "gems", "diamond", "diamonds", "coin", "coins", "gold", "token", "tokens", "key", "keys",
            "ticket", "tickets", "hammer", "hammers", "dollar", "dollars", "usd", "eur", "euro", "euros", "cash", "credit", "credits", "money" };
        static readonly char[] CurrencySigns = { '$', '€', '£', '¥', '₩', '₹', '₽' };   // $ euro pound yen won rupee rouble
        static readonly Regex Price = new Regex(@"\d+[.,]\d\d\b", RegexOptions.CultureInvariant);

        internal static List<string> Tokens(string text)
        {
            var list = new List<string>();
            var sb = new System.Text.StringBuilder();
            foreach (char ch in (text ?? "") + " ")
            {
                if (char.IsLetterOrDigit(ch)) sb.Append(char.ToLowerInvariant(ch));
                else if (sb.Length > 0) { list.Add(sb.ToString()); sb.Clear(); }
            }
            return list;
        }

        static bool IsNumber(string t)
        {
            if (t.Length == 0 || !char.IsDigit(t[0])) return false;
            for (int i = 1; i < t.Length; i++) if (!char.IsDigit(t[i]) && t[i] != 'k' && t[i] != 'm' && t[i] != 'b' && t[i] != 'x') return false;
            return true;
        }

        internal static bool IsWord(string token, IEnumerable<string> list)
        {
            string alt = token.Replace("rn", "m");   // OCR reads an m as "rn" now and then
            foreach (string w in list)
            {
                if (token == w || alt == w) return true;
                // one wrong letter in a word of five or more ("pr1ce", "upgrade" read as "upgrode")
                if (w.Length >= 5 && token.Length == w.Length)
                {
                    int diff = 0;
                    for (int i = 0; i < w.Length && diff <= 1; i++) if (token[i] != w[i]) diff++;
                    if (diff <= 1) return true;
                }
            }
            return false;
        }

        /// <summary>True when the text holds a currency sign or a price such as 1.99.</summary>
        public static bool HasPrice(string text)
        {
            string all = text ?? "";
            return all.IndexOfAny(CurrencySigns) >= 0 || Price.IsMatch(all);
        }

        /// <summary>
        /// Why the text keeps a tap out (a short phrase naming the word), or null when it is clean. <paramref name="allowed"/> names words that
        /// one narrow, written exception may show (the Shop carve-out's "shop" on the navigation icon); every other word still refuses.
        /// </summary>
        public static string Refusal(string text, params string[] allowed)
        {
            string all = text ?? "";
            if (all.IndexOfAny(CurrencySigns) >= 0) return "a currency sign";
            if (Price.IsMatch(all)) return "a price (" + Price.Match(all).Value + ")";
            var skip = new HashSet<string>(allowed ?? new string[0], StringComparer.OrdinalIgnoreCase);
            var tokens = Tokens(all);
            for (int i = 0; i < tokens.Count; i++)
            {
                if (skip.Contains(tokens[i])) continue;
                if (IsWord(tokens[i], Refused)) return "the word \"" + tokens[i] + "\"";
                if (IsWord(tokens[i], Currency) && ((i > 0 && IsNumber(tokens[i - 1])) || (i + 1 < tokens.Count && IsNumber(tokens[i + 1]))))
                    return "a number next to \"" + tokens[i] + "\"";
            }
            return null;
        }

        static readonly string[] Spending = { "buy", "buying", "bought", "purchase", "purchased", "price", "pay", "paid", "payment", "cost", "costs", "spend", "spent",
            "gem", "gems", "diamond", "diamonds", "skip", "confirm", "yes", "offer", "offers", "pack", "packs", "bundle", "sale", "deal", "deals", "vip", "premium",
            "subscribe", "subscription", "usd", "money", "cash", "recharge", "topup" };

        /// <summary>
        /// The Shop carve-out's word check (the event-token card may show token counts, so only buying and spending words refuse): why the text
        /// refuses, or null.
        /// </summary>
        public static string SpendRefusal(string text)
        {
            foreach (string t in Tokens(text)) if (IsWord(t, Spending)) return "the word \"" + t + "\"";
            return null;
        }

        /// <summary>True when the text holds the word Free or Collect (the free event-token button of the Shop carve-out).</summary>
        public static bool SaysFree(string text)
        {
            return Tokens(text).Any(t => IsWord(t, new[] { "free", "collect" }));
        }

        /// <summary>Reads a region with and without inverted colours (light text on dark buttons, dark text on light panels) and joins the text.</summary>
        public static string Read(IOcr ocr, Frame frame, Rect region)
        {
            if (ocr == null) throw new OcrUnavailableException("text recognition is not available");
            Rect r = region.Intersect(frame.Bounds);
            if (r.IsEmpty) return "";
            var parts = new List<string>();
            foreach (OcrPreprocess pre in new[] { OcrPreprocess.None, OcrPreprocess.Invert })
            {
                OcrLine[] lines = ocr.Read(frame, r, 2, pre) ?? new OcrLine[0];
                parts.AddRange(lines.Select(l => l.Text));
            }
            return string.Join(" ", parts);
        }
    }
}
