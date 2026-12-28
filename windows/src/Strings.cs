// Words on screen: the Mac app's Localizable.strings, read from inside the exe, plus strings/<lang>.strings
// for the few lines only Windows has. One set of translations for both apps.
// The language is Windows' display language; one CliPeg does not have falls back to English.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace CliPeg
{
    static class Strings
    {
        public static readonly string[] Languages = { "az", "el", "en", "es", "fr", "gl", "hi", "it", "ja", "ko", "pt-BR", "ru", "tr", "vi", "zh-Hans" };
        public static string Language { get; private set; } = "en";
        static Dictionary<string, string> table = new Dictionary<string, string>();
        static Dictionary<string, string> english = new Dictionary<string, string>();

        static Strings() { Load(Pick(CultureInfo.CurrentUICulture)); }

        public static string Pick(CultureInfo c)
        {
            for (; c != null && c.Name != ""; c = c.Parent)
            {
                var n = c.Name;
                if (n.StartsWith("zh"))
                    return n == "zh-Hans" || n == "zh-CN" || n == "zh-SG" || n == "zh-Hans-CN" || n == "zh-Hans-SG" ? "zh-Hans" : "en";
                if (n.StartsWith("pt")) return "pt-BR";
                var two = c.TwoLetterISOLanguageName;
                if (Languages.Contains(two)) return two;
            }
            return "en";
        }

        public static void Load(string lang)
        {
            Language = Languages.Contains(lang) ? lang : "en";
            english = Read("en");
            table = Language == "en" ? english : Read(Language);
        }

        static Dictionary<string, string> Read(string lang)
        {
            var d = new Dictionary<string, string>();
            var me = Assembly.GetExecutingAssembly();
            foreach (var name in me.GetManifestResourceNames())
            {
                var n = name.Replace('\\', '/');
                bool mac = n.StartsWith("strings/" + lang + ".lproj/");
                bool win = n == "strings/win/" + lang + ".strings";
                if (!mac && !win) continue;
                using (var s = me.GetManifestResourceStream(name))
                using (var r = new StreamReader(s, Encoding.UTF8, true))
                    foreach (var kv in Parse(r.ReadToEnd()))
                        if (win || !d.ContainsKey(kv.Key)) d[kv.Key] = kv.Value; // Windows lines win
            }
            return d;
        }

        static readonly Regex Line = new Regex("^\\s*\"((?:[^\"\\\\]|\\\\.)*)\"\\s*=\\s*\"((?:[^\"\\\\]|\\\\.)*)\"\\s*;", RegexOptions.Multiline);

        public static IEnumerable<KeyValuePair<string, string>> Parse(string text)
        {
            text = Regex.Replace(text, @"/\*.*?\*/", "", RegexOptions.Singleline);
            foreach (Match m in Line.Matches(text))
                yield return new KeyValuePair<string, string>(Unescape(m.Groups[1].Value), Unescape(m.Groups[2].Value));
        }

        static string Unescape(string s)
        {
            if (s.IndexOf('\\') < 0) return s;
            var b = new StringBuilder();
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] != '\\' || i == s.Length - 1) { b.Append(s[i]); continue; }
                char c = s[++i];
                b.Append(c == 'n' ? '\n' : c == 't' ? '\t' : c);
            }
            return b.ToString();
        }

        /// The words for an English key.
        public static string L(string key) =>
            table.TryGetValue(key, out var v) ? v : english.TryGetValue(key, out v) ? v : key;

        /// With %@, %d and %1$@ filled in.
        public static string F(string key, params object[] args) => Format(L(key), args);

        public static string Format(string pattern, object[] args)
        {
            var b = new StringBuilder();
            int next = 0;
            for (int i = 0; i < pattern.Length; i++)
            {
                char c = pattern[i];
                if (c != '%' || i == pattern.Length - 1) { b.Append(c); continue; }
                if (pattern[i + 1] == '%') { b.Append('%'); i++; continue; }
                var m = Regex.Match(pattern.Substring(i + 1), @"^(?:(\d+)\$)?(@|d|ld|lld|f|\.\df)");
                if (!m.Success) { b.Append(c); continue; }
                int at = m.Groups[1].Success ? int.Parse(m.Groups[1].Value) - 1 : next++;
                if (at >= 0 && at < args.Length) b.Append(Convert.ToString(args[at], CultureInfo.CurrentCulture));
                i += m.Length;
            }
            return b.ToString();
        }

        public static string AppName => "CliPeg";

        /// 1.2 MB, 340 KB: decimal units, as File Explorer's own sizes are not (they are 1024s),
        /// but as the Mac app shows them, so the two apps agree.
        public static string Bytes(long n)
        {
            if (n < 1000) return n + " B";
            string[] u = { "KB", "MB", "GB", "TB" };
            double v = n;
            int i = -1;
            do { v /= 1000; i++; } while (v >= 1000 && i < u.Length - 1);
            return v.ToString(v < 10 ? "0.#" : "0", CultureInfo.CurrentCulture) + " " + u[i];
        }
    }
}
