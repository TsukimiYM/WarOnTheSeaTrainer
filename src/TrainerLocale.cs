// Copyright (C) 2026 TsukimiYM | GPL-3.0-only with Host Application Linking Exception (see LICENSE and LICENSE-EXCEPTION.md)
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using BepInEx.Configuration;

namespace WotsTrainer109A
{
    public static class TrainerLocale
    {
        private const string Prefix = "WotsTrainer109A.locales.";
        private const string Suffix = ".lang";
        private static readonly string[] Preferred = { "zh-CN", "en", "ja", "ko", "de", "fr", "ru", "es" };
        private static readonly Dictionary<string, Dictionary<string, string>> translations =
            new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        private static ConfigEntry<string> language;

        public static string CurrentCode { get; private set; } = "zh-CN";
        public static string[] AvailableCodes { get; private set; }
        public static string[] AvailableNames { get; private set; }
        public static bool IsCompactCjk
        {
            get { return CurrentCode == "zh-CN" || CurrentCode == "ja" || CurrentCode == "ko"; }
        }

        public static void BindConfig(ConfigFile config)
        {
            language = config.Bind("General", "Language", "zh-CN", "Interface language code.");
            translations.Clear();
            var assembly = typeof(TrainerPlugin).Assembly;
            foreach (string name in assembly.GetManifestResourceNames())
            {
                if (!name.StartsWith(Prefix, StringComparison.Ordinal) || !name.EndsWith(Suffix, StringComparison.OrdinalIgnoreCase))
                    continue;
                string code = Path.GetFileNameWithoutExtension(name.Substring(Prefix.Length));
                using (Stream stream = assembly.GetManifestResourceStream(name))
                    Load(code, stream);
            }

            if (!String.IsNullOrEmpty(assembly.Location))
                LoadExternal(Path.Combine(Path.GetDirectoryName(assembly.Location), "locales"));

            var codes = new List<string>();
            var extra = new List<string>(translations.Keys);
            foreach (string code in Preferred)
            {
                int index = extra.FindIndex(item => String.Equals(item, code, StringComparison.OrdinalIgnoreCase));
                if (index < 0) continue;
                codes.Add(code);
                extra.RemoveAt(index);
            }
            extra.Sort(StringComparer.OrdinalIgnoreCase);
            codes.AddRange(extra);
            AvailableCodes = codes.ToArray();
            AvailableNames = new string[codes.Count];
            for (int i = 0; i < codes.Count; i++)
            {
                string name;
                AvailableNames[i] = translations[codes[i]].TryGetValue("meta.name", out name) && name.Length > 0
                    ? name : codes[i];
            }
            CurrentCode = FindCode(language.Value) ?? "zh-CN";
        }

        private static void LoadExternal(string directory)
        {
            if (!Directory.Exists(directory)) return;
            string[] paths;
            try { paths = Directory.GetFiles(directory, "*.lang"); }
            catch (IOException error) { TrainerPlugin.Report(error); return; }
            catch (UnauthorizedAccessException error) { TrainerPlugin.Report(error); return; }

            foreach (string path in paths)
            {
                try
                {
                    using (Stream stream = File.OpenRead(path))
                        Load(Path.GetFileNameWithoutExtension(path), stream);
                }
                catch (IOException error) { TrainerPlugin.Report(error); }
                catch (UnauthorizedAccessException error) { TrainerPlugin.Report(error); }
            }
        }

        private static void Load(string code, Stream stream)
        {
            if (String.IsNullOrEmpty(code)) return;
            Dictionary<string, string> entries;
            if (!translations.TryGetValue(code, out entries))
                translations[code] = entries = new Dictionary<string, string>(StringComparer.Ordinal);
            using (var reader = new StreamReader(stream, Encoding.UTF8, true))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    line = line.Trim();
                    if (line.Length == 0 || line[0] == '#') continue;
                    int split = line.IndexOf('=');
                    if (split <= 0) continue;
                    entries[line.Substring(0, split).Trim()] = line.Substring(split + 1).Trim().Replace("\\n", "\n");
                }
            }
        }

        private static string FindCode(string code)
        {
            foreach (string available in AvailableCodes)
                if (String.Equals(available, code, StringComparison.OrdinalIgnoreCase)) return available;
            return null;
        }

        public static void SetLanguage(string code)
        {
            string next = FindCode(code);
            if (next == null) return;
            ConfigFile config = language.ConfigFile;
            bool autoSave = config.SaveOnConfigSet;
            string previous = language.Value;
            config.SaveOnConfigSet = false;
            try
            {
                language.Value = next;
                config.Save();
                CurrentCode = next;
            }
            catch
            {
                language.Value = previous;
                throw;
            }
            finally { config.SaveOnConfigSet = autoSave; }
        }

        private static string Lookup(string code, string key)
        {
            Dictionary<string, string> entries;
            string value;
            return translations.TryGetValue(code, out entries) && entries.TryGetValue(key, out value) ? value : null;
        }

        public static string T(string key)
        {
            // Consumable labels use Chinese and English.
            // Do not let an older external localization for another language shadow English.
            if (key != null && key.StartsWith("cons.", StringComparison.Ordinal) &&
                !String.Equals(CurrentCode,"zh-CN", StringComparison.OrdinalIgnoreCase))
                return Lookup("en", key) ?? key;
            return Lookup(CurrentCode, key) ?? Lookup("en", key) ?? Lookup("zh-CN", key) ?? key;
        }

        public static string F(string key, params object[] args)
        {
            string format = T(key);
            try { return String.Format(CultureInfo.InvariantCulture, format, args); }
            catch (FormatException) { return format; }
        }
    }
}
