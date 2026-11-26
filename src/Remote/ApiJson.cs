using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace AnvilAide.Remote
{
    /// <summary>
    /// Writes API responses as JSON with camelCase member names. Own writer so NaN/Infinity become null (JavaScriptSerializer
    /// would emit invalid JSON) and so dictionaries and DateTime values never leak into the phone contract.
    /// </summary>
    public static class ApiJson
    {
        static readonly Dictionary<Type, MemberInfo[]> members = new Dictionary<Type, MemberInfo[]>();

        public static string Write(object value)
        {
            var sb = new StringBuilder();
            Write(sb, value, 0);
            return sb.ToString();
        }

        static void Write(StringBuilder sb, object v, int depth)
        {
            if (v == null) { sb.Append("null"); return; }
            if (depth > 16) { sb.Append("null"); return; }
            if (v is string) { Quote(sb, (string)v); return; }
            if (v is bool) { sb.Append((bool)v ? "true" : "false"); return; }
            if (v is double || v is float)
            {
                double d = Convert.ToDouble(v, CultureInfo.InvariantCulture);
                if (double.IsNaN(d) || double.IsInfinity(d)) sb.Append("null");
                else sb.Append(d.ToString("R", CultureInfo.InvariantCulture));
                return;
            }
            if (v is decimal || v is int || v is long || v is short || v is byte || v is uint || v is ulong || v is ushort || v is sbyte)
            {
                sb.Append(Convert.ToString(v, CultureInfo.InvariantCulture));
                return;
            }
            if (v is Enum) { Quote(sb, v.ToString()); return; }
            if (v is DateTime) { sb.Append(Epoch.Ms((DateTime)v).ToString(CultureInfo.InvariantCulture)); return; }
            var dict = v as IDictionary;
            if (dict != null)
            {
                sb.Append('{');
                bool first = true;
                foreach (DictionaryEntry e in dict)
                {
                    if (!first) sb.Append(',');
                    first = false;
                    Quote(sb, Convert.ToString(e.Key, CultureInfo.InvariantCulture));
                    sb.Append(':');
                    Write(sb, e.Value, depth + 1);
                }
                sb.Append('}');
                return;
            }
            var list = v as IEnumerable;
            if (list != null)
            {
                sb.Append('[');
                bool first = true;
                foreach (object item in list)
                {
                    if (!first) sb.Append(',');
                    first = false;
                    Write(sb, item, depth + 1);
                }
                sb.Append(']');
                return;
            }
            sb.Append('{');
            bool any = false;
            foreach (MemberInfo m in MembersOf(v.GetType()))
            {
                object value;
                try
                {
                    var p = m as PropertyInfo;
                    value = p != null ? p.GetValue(v, null) : ((FieldInfo)m).GetValue(v);
                }
                catch (Exception) { continue; }
                if (any) sb.Append(',');
                any = true;
                Quote(sb, CamelCase(m.Name));
                sb.Append(':');
                Write(sb, value, depth + 1);
            }
            sb.Append('}');
        }

        static MemberInfo[] MembersOf(Type t)
        {
            lock (members)
            {
                MemberInfo[] found;
                if (members.TryGetValue(t, out found)) return found;
                found = t.GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.CanRead && p.GetIndexParameters().Length == 0).Cast<MemberInfo>()
                    .Concat(t.GetFields(BindingFlags.Public | BindingFlags.Instance)).ToArray();
                members[t] = found;
                return found;
            }
        }

        public static string CamelCase(string name)
        {
            if (string.IsNullOrEmpty(name) || !char.IsUpper(name[0])) return name;
            return char.ToLowerInvariant(name[0]) + name.Substring(1);
        }

        static void Quote(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    case '<': sb.Append("\\u003c"); break;   // never lets "</script>" through if the JSON is ever inlined
                    default:
                        if (c < 32 || (int)c == 0x2028 || (int)c == 0x2029) sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }
    }

    /// <summary>Downscales and/or re-encodes the latest frame for the phone (a 1080x1920 PNG is heavy on a mobile connection).</summary>
    public static class FrameEncoder
    {
        static readonly object Gate = new object();
        static string lastKey;
        static byte[] lastBytes;

        public static string ContentType(bool jpeg) { return jpeg ? "image/jpeg" : "image/png"; }

        public static string Etag(byte[] png, int width, bool jpeg)
        {
            using (var md5 = MD5.Create())
                return "\"" + BitConverter.ToString(md5.ComputeHash(png)).Replace("-", "").ToLowerInvariant() + "-" + width + (jpeg ? "j" : "p") + "\"";
        }

        /// <summary>width 0 keeps the size. On any failure the original PNG is returned unchanged (with the PNG content type).</summary>
        public static byte[] Encode(byte[] png, int width, bool jpeg, out bool isJpeg)
        {
            isJpeg = false;
            if (width <= 0 && !jpeg) return png;
            string key = Etag(png, width, jpeg);
            lock (Gate)
            {
                if (key == lastKey && lastBytes != null) { isJpeg = jpeg; return lastBytes; }
                try
                {
                    using (var input = new MemoryStream(png))
                    using (var source = new Bitmap(input))
                    {
                        int w = width > 0 ? Math.Min(width, source.Width) : source.Width;
                        int h = (int)Math.Round(source.Height * (double)w / source.Width);
                        using (var target = new Bitmap(w, h, PixelFormat.Format24bppRgb))
                        {
                            using (var g = Graphics.FromImage(target))
                            {
                                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                                g.DrawImage(source, new Rectangle(0, 0, w, h));
                            }
                            var output = new MemoryStream();
                            if (jpeg)
                            {
                                var codec = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
                                using (var ps = new EncoderParameters(1))
                                {
                                    ps.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 72L);
                                    target.Save(output, codec, ps);
                                }
                            }
                            else target.Save(output, ImageFormat.Png);
                            lastKey = key; lastBytes = output.ToArray();
                            isJpeg = jpeg;
                            return lastBytes;
                        }
                    }
                }
                catch (Exception) { return png; }
            }
        }
    }
}
