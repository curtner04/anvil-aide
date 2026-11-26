using System;
using System.Text;
using System.Web.Script.Serialization;

namespace AnvilAide.Core
{
    /// <summary>JSON helpers over JavaScriptSerializer (the only JSON stack in .NET Framework 4.8 without extra packages).</summary>
    public static class Json
    {
        static JavaScriptSerializer Create()
        {
            return new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 64 };
        }

        public static string Serialize(object value)
        {
            return Create().Serialize(value);
        }

        /// <summary>Serializes with two-space indentation so settings files stay readable and diff-friendly.</summary>
        public static string SerializeIndented(object value)
        {
            return Indent(Serialize(value));
        }

        public static T Deserialize<T>(string json)
        {
            return Create().Deserialize<T>(json);
        }

        /// <summary>Returns false (and default) instead of throwing when the text is not valid JSON for T.</summary>
        public static bool TryDeserialize<T>(string json, out T value)
        {
            try
            {
                value = Create().Deserialize<T>(json);
                return value != null;
            }
            catch (Exception)
            {
                value = default(T);
                return false;
            }
        }

        /// <summary>Re-indents compact JSON. String contents are copied verbatim.</summary>
        public static string Indent(string json)
        {
            var sb = new StringBuilder(json.Length * 2);
            int depth = 0;
            bool inString = false;
            for (int i = 0; i < json.Length; i++)
            {
                char c = json[i];
                if (inString)
                {
                    sb.Append(c);
                    if (c == '\\' && i + 1 < json.Length) sb.Append(json[++i]);
                    else if (c == '"') inString = false;
                    continue;
                }
                switch (c)
                {
                    case '"': inString = true; sb.Append(c); break;
                    case '{':
                    case '[':
                        sb.Append(c);
                        // Keep empty containers on one line.
                        if (i + 1 < json.Length && (json[i + 1] == '}' || json[i + 1] == ']')) { sb.Append(json[++i]); break; }
                        depth++;
                        NewLine(sb, depth);
                        break;
                    case '}':
                    case ']':
                        depth--;
                        NewLine(sb, depth);
                        sb.Append(c);
                        break;
                    case ',': sb.Append(c); NewLine(sb, depth); break;
                    case ':': sb.Append(": "); break;
                    default: sb.Append(c); break;
                }
            }
            return sb.ToString();
        }

        static void NewLine(StringBuilder sb, int depth)
        {
            sb.Append('\n');
            sb.Append(' ', Math.Max(0, depth) * 2);
        }
    }
}
