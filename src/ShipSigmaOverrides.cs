// Copyright (C) 2026 TsukimiYM | GPL-3.0-only with Host Application Linking Exception (see LICENSE and LICENSE-EXCEPTION.md)
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security;
using System.Text;
using BepInEx;

namespace WotsExtendedTrainer
{
    internal static class ShipSigmaOverrides
    {
        private const int MaxBytes = 128 * 1024;
        private const int MaxBadLineWarnings = 5;
        private const string RelativeName = "ship-sigma.ini";
        private static readonly Dictionary<string, float> Empty =
            new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        private static Dictionary<string, float> values = Empty;

        internal static void Clear()
        {
            values = Empty;
        }

        internal static float Get(string id, float fallback)
        {
            float value;
            return id != null && values.TryGetValue(id, out value) ? value : fallback;
        }

        internal static void Load()
        {
            LoadFromConfigDirectory(Paths.ConfigPath, TrainerPlugin.ReportWarning);
        }

        internal static void LoadFromConfigDirectory(string directory, Action<string> warn)
        {
            Clear();
            if (String.IsNullOrEmpty(directory))
            {
                Warn(warn, "BepInEx config path unavailable; ship Sigma overrides disabled.");
                return;
            }
            string path = Path.Combine(directory, RelativeName);
            // Only a genuinely missing new file can trigger this optional
            // migration message. Never read or modify the old file.
            if (LoadFileCore(path, warn) && File.Exists(Path.Combine(directory, "WotsTrainer/ship-sigma.ini")))
                Warn(warn, "optional legacy config/WotsTrainer/ship-sigma.ini ignored; using default values. Move that file to BepInEx/config/ship-sigma.ini if you want those overrides again.");
        }

        // Optional config file; never create or modify it. A failed read discards
        // any previous snapshot rather than keeping stale overrides.
        internal static void LoadFile(string path, Action<string> warn)
        {
            LoadFileCore(path, warn);
        }

        // Returns true only when the optional file or its parent is absent.
        private static bool LoadFileCore(string path, Action<string> warn)
        {
            Clear();
            try
            {
                using (var stream = File.OpenRead(path))
                {
                    if (stream.Length > MaxBytes)
                    {
                        Warn(warn, "exceeds 128 KiB; entire file ignored.");
                        return false;
                    }
                    // Bounded even if the file grows between opening and reading.
                    byte[] bytes = new byte[MaxBytes + 1];
                    int count = 0;
                    while (count < bytes.Length)
                    {
                        int n = stream.Read(bytes, count, bytes.Length - count);
                        if (n == 0) break;
                        count += n;
                    }
                    if (count > MaxBytes)
                    {
                        Warn(warn, "exceeds 128 KiB; entire file ignored.");
                        return false;
                    }
                    // Accept a UTF-8 BOM; reject malformed UTF-8 rather than
                    // introducing replacement characters into the IDs.
                    int start = count >= 3 && bytes[0] == 0xef && bytes[1] == 0xbb && bytes[2] == 0xbf ? 3 : 0;
                    LoadText(new UTF8Encoding(false, true).GetString(bytes, start, count - start), warn);
                }
            }
            catch (FileNotFoundException) { return true; }
            catch (DirectoryNotFoundException) { return true; }
            catch (DecoderFallbackException) { Warn(warn, "invalid UTF-8; entire file ignored."); }
            catch (IOException ex) { Warn(warn, "read failed (" + ex.GetType().Name + "); entire file ignored."); }
            catch (UnauthorizedAccessException) { Warn(warn, "access denied; entire file ignored."); }
            catch (SecurityException) { Warn(warn, "access denied; entire file ignored."); }
            catch (ArgumentException) { Warn(warn, "invalid file path; entire file ignored."); }
            catch (NotSupportedException) { Warn(warn, "unsupported file path; entire file ignored."); }
            return false;
        }

        // In-memory entry point used by the same loader and isolated tests.
        internal static void LoadText(string text, Action<string> warn)
        {
            Clear();
            if (String.IsNullOrEmpty(text)) return;
            if (text.Length > MaxBytes || Encoding.UTF8.GetByteCount(text) > MaxBytes)
            {
                Warn(warn, "exceeds 128 KiB; entire file ignored.");
                return;
            }

            var parsed = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
            int lineNumber = 0;
            int badLines = 0;
            using (var reader = new StringReader(text))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    lineNumber++;
                    if (lineNumber == 1 && line.Length > 0 && line[0] == '\ufeff') line = line.Substring(1);
                    line = line.Trim();
                    if (line.Length == 0 || line[0] == '#' || line[0] == ';') continue;

                    int split = line.IndexOf('=');
                    string key = split > 0 ? line.Substring(0, split).Trim() : "";
                    string raw = split > 0 ? line.Substring(split + 1).Trim() : "";
                    decimal value;
                    if (IsValidId(key) && IsDecimal(raw) &&
                        Decimal.TryParse(raw, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value) &&
                        value >= 0.1m && value <= 4m)
                    {
                        parsed[key] = (float)value;
                        continue;
                    }

                    ++badLines;
                    if (badLines <= MaxBadLineWarnings)
                        Warn(warn, "line " + lineNumber.ToString(CultureInfo.InvariantCulture) +
                            " ignored: expected unit_id = decimal Sigma (0.1 to 4).");
                }
            }
            if (badLines > MaxBadLineWarnings)
                Warn(warn, badLines.ToString(CultureInfo.InvariantCulture) +
                    " invalid lines in total; additional line warnings suppressed.");
            values = parsed;
        }

        private static bool IsValidId(string id)
        {
            if (id.Length == 0 || id.Length > 128 || !IsAsciiAlphanumeric(id[0])) return false;
            for (int i = 1; i < id.Length; i++)
                if (!IsAsciiAlphanumeric(id[i]) && id[i] != '_' && id[i] != '-' && id[i] != ' ' && id[i] != '&') return false;
            return true;
        }

        private static bool IsAsciiAlphanumeric(char c)
        {
            return (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9');
        }

        private static bool IsDecimal(string text)
        {
            bool decimalPoint = false;
            bool digit = false;
            foreach (char c in text)
            {
                if (c >= '0' && c <= '9') digit = true;
                else if (c == '.' && !decimalPoint) decimalPoint = true;
                else return false;
            }
            return digit;
        }

        private static void Warn(Action<string> warn, string message)
        {
            if (warn != null) warn(RelativeName + ": " + message);
        }
    }
}
