// Copyright (C) 2026 TsukimiYM | GPL-3.0-only with Host Application Linking Exception (see LICENSE and LICENSE-EXCEPTION.md)
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace WotsTrainer109A
{
    // Unity 5.6 JsonUtility omits List<FleetSensorEntry> inside plugin wrapper types.
    // Encode/decode only the top-level enhancedFleets property while leaving all other fields verbatim.
    internal static class FleetSensorCodec
    {
        private sealed class JsonScanner
        {
            internal readonly string Text;
            internal int Pos;

            internal JsonScanner(string text)
            {
                if (text == null) throw new FormatException("Missing JSON text.");
                Text = text;
            }

            internal void Space()
            {
                while (Pos < Text.Length && " \r\n\t".IndexOf(Text[Pos]) >= 0) Pos++;
            }

            internal bool Take(char ch)
            {
                Space();
                if (Pos >= Text.Length || Text[Pos] != ch) return false;
                Pos++;
                return true;
            }

            internal void Expect(char ch)
            {
                if (!Take(ch)) throw new FormatException("Expected " + ch);
            }

            internal string ReadString()
            {
                Expect('"');
                var sb = new StringBuilder();
                while (Pos < Text.Length)
                {
                    char c = Text[Pos++];
                    if (c == '"') return sb.ToString();
                    if (c < ' ') throw new FormatException("Unescaped control character in JSON string.");
                    if (c != '\\')
                    {
                        sb.Append(c);
                        continue;
                    }
                    if (Pos >= Text.Length) throw new FormatException("Truncated JSON escape.");
                    char esc = Text[Pos++];
                    switch (esc)
                    {
                        case '"':
                        case '/':
                        case '\\':
                            sb.Append(esc);
                            break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'u':
                            ushort code;
                            if (Pos + 4 > Text.Length ||
                                !UInt16.TryParse(Text.Substring(Pos, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out code))
                                throw new FormatException("Invalid unicode escape in JSON string.");
                            Pos += 4;
                            sb.Append((char)code);
                            break;
                        default:
                            throw new FormatException("Invalid escape in JSON string.");
                    }
                }
                throw new FormatException("Unterminated JSON string.");
            }

            internal void SkipValue(int depth)
            {
                Space();
                if (depth > 96 || Pos >= Text.Length) throw new FormatException("Invalid JSON nesting or unexpected end.");
                char c = Text[Pos];
                if (c == '"')
                {
                    ReadString();
                    return;
                }
                if (c == '{')
                {
                    Pos++;
                    if (Take('}')) return;
                    do
                    {
                        ReadString();
                        Expect(':');
                        SkipValue(depth + 1);
                    } while (Take(','));
                    Expect('}');
                    return;
                }
                if (c == '[')
                {
                    Pos++;
                    if (Take(']')) return;
                    do
                    {
                        SkipValue(depth + 1);
                    } while (Take(','));
                    Expect(']');
                    return;
                }
                int start = Pos;
                while (Pos < Text.Length && " \t\r\n,}]".IndexOf(Text[Pos]) < 0) Pos++;
                if (start == Pos) throw new FormatException("Expected JSON value.");
            }
        }

        private static void Locate(string raw, out int start, out int end, out int close, out bool hasFields)
        {
            var scanner = new JsonScanner(raw);
            scanner.Expect('{');
            start = -1;
            end = -1;
            hasFields = false;
            scanner.Space();
            if (!scanner.Take('}'))
            {
                do
                {
                    hasFields = true;
                    string key = scanner.ReadString();
                    scanner.Expect(':');
                    scanner.Space();
                    int valueStart = scanner.Pos;
                    scanner.SkipValue(0);
                    if (key == "enhancedFleets")
                    {
                        if (start >= 0) throw new FormatException("Duplicate enhancedFleets key.");
                        start = valueStart;
                        end = scanner.Pos;
                    }
                } while (scanner.Take(','));
                scanner.Expect('}');
            }
            close = scanner.Pos - 1;
            scanner.Space();
            if (scanner.Pos != raw.Length) throw new FormatException("Trailing characters after JSON object.");
        }

        private static void AppendQuoted(StringBuilder sb, string value)
        {
            sb.Append('"');
            foreach (char c in value ?? String.Empty)
            {
                if (c == '"' || c == '\\')
                {
                    sb.Append('\\');
                    sb.Append(c);
                }
                else if (c < ' ' || Char.IsSurrogate(c))
                {
                    sb.Append("\\u");
                    sb.Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                }
                else
                {
                    sb.Append(c);
                }
            }
            sb.Append('"');
        }

        internal static string Write(string raw, List<FleetSensorEntry> entries)
        {
            int start, end, close;
            bool hasFields;
            Locate(raw, out start, out end, out close, out hasFields);
            var sb = new StringBuilder("[");
            bool first = true;
            if (entries != null)
            {
                for (int i = 0; i < entries.Count; i++)
                {
                    FleetSensorEntry entry = entries[i];
                    if (entry == null || entry.ships == null || entry.ships.Count == 0) continue;
                    if (!first) sb.Append(',');
                    first = false;
                    sb.Append("{\"mobileName\":");
                    AppendQuoted(sb, entry.mobileName);
                    sb.Append(",\"ships\":[");
                    for (int k = 0; k < entry.ships.Count; k++)
                    {
                        if (k != 0) sb.Append(',');
                        AppendQuoted(sb, entry.ships[k]);
                    }
                    sb.Append("]}");
                }
            }
            sb.Append(']');
            string arrayJson = sb.ToString();
            return start < 0
                ? raw.Insert(close, (hasFields ? "," : String.Empty) + "\"enhancedFleets\":" + arrayJson)
                : raw.Substring(0, start) + arrayJson + raw.Substring(end);
        }

        internal static List<FleetSensorEntry> Read(string raw)
        {
            int start, end, close;
            bool hasFields;
            Locate(raw, out start, out end, out close, out hasFields);
            var list = new List<FleetSensorEntry>();
            if (start < 0 || (end - start == 4 && String.CompareOrdinal(raw, start, "null", 0, 4) == 0))
                return list;

            var scanner = new JsonScanner(raw) { Pos = start };
            scanner.Expect('[');
            if (scanner.Take(']'))
            {
                if (scanner.Pos != end) throw new FormatException("Malformed enhancedFleets array.");
                return list;
            }
            do
            {
                scanner.Expect('{');
                string mobileName = null;
                List<string> ships = null;
                if (!scanner.Take('}'))
                {
                    do
                    {
                        string key = scanner.ReadString();
                        scanner.Expect(':');
                        if (key == "mobileName")
                        {
                            scanner.Space();
                            if (scanner.Text.Length - scanner.Pos >= 4 &&
                                String.CompareOrdinal(scanner.Text, scanner.Pos, "null", 0, 4) == 0 &&
                                (scanner.Pos + 4 == scanner.Text.Length || " \t\r\n,}".IndexOf(scanner.Text[scanner.Pos + 4]) >= 0))
                            {
                                scanner.Pos += 4;
                                mobileName = null;
                            }
                            else
                            {
                                mobileName = scanner.ReadString();
                            }
                        }
                        else if (key == "ships")
                        {
                            if (ships != null) throw new FormatException("Duplicate ships key in enhancedFleets.");
                            ships = new List<string>();
                            scanner.Expect('[');
                            if (!scanner.Take(']'))
                            {
                                do
                                {
                                    ships.Add(scanner.ReadString());
                                } while (scanner.Take(','));
                                scanner.Expect(']');
                            }
                        }
                        else
                        {
                            scanner.SkipValue(0);
                        }
                    } while (scanner.Take(','));
                    scanner.Expect('}');
                }
                if (ships != null && ships.Count > 0)
                    list.Add(new FleetSensorEntry { mobileName = mobileName, ships = ships });
            } while (scanner.Take(','));
            scanner.Expect(']');
            if (scanner.Pos != end) throw new FormatException("Malformed enhancedFleets array.");
            return list;
        }
    }
}
