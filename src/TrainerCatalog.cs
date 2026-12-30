// Copyright (C) 2026 TsukimiYM | GPL-3.0-only with Host Application Linking Exception (see LICENSE and LICENSE-EXCEPTION.md)
using System;
using System.Text;

namespace WotsTrainer109A
{
    internal static class TrainerCatalog
    {
        internal static string NormalizeSearch(string value)
        {
            var normalized = new StringBuilder(value.Length);
            foreach (char original in value)
            {
                char c = original == '戦' ? '战' : original == '艦' ? '舰' : original;
                if (c >= '！' && c <= '～') c = (char)(c - 0xFEE0);
                if (Char.IsLetterOrDigit(c)) normalized.Append(Char.ToUpperInvariant(c));
            }
            return normalized.ToString();
        }

        internal static string AircraftTitle(string name)
        {
            int end = 0;
            bool digit = false;
            while (end < name.Length)
            {
                char c = name[end];
                if (!((c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '-')) break;
                digit |= c >= '0' && c <= '9';
                end++;
            }
            if (digit && end > 1 && end < name.Length && name[end] >= '\u3040' && name[end] <= '\u9fff') return name.Insert(end, " ");
            return name;
        }
    }
}
