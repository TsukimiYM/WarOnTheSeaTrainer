using System;
using System.Reflection;
using WotsTrainer109A;

[assembly: AssemblyTitle("War on the Sea Trainer (Extended)")]
[assembly: AssemblyDescription("BepInEx trainer plugin for War on the Sea 1.09A (Extended). Licensed under GNU GPL v3.0 with Host Application Linking Exception.")]
[assembly: AssemblyCompany("TsukimiYM")]
[assembly: AssemblyProduct("War on the Sea Trainer (Extended)")]
[assembly: AssemblyCopyright("Copyright (C) 2026 TsukimiYM. Licensed under GNU GPL v3.0 with Host Application Linking Exception.")]
[assembly: AssemblyVersion("1.1.0.0")]
[assembly: AssemblyFileVersion("1.1.0.0")]
[assembly: AssemblyInformationalVersion(TrainerPlugin.DisplayVersion + "+gpl3")]
[assembly: AssemblyLicenseMetadata("Author", "TsukimiYM")]
[assembly: AssemblyLicenseMetadata("SPDX-License-Identifier", "GPL-3.0-only")]
[assembly: AssemblyLicenseMetadata("LicenseException", "Host Application Linking Exception (GPLv3 Section 7)")]
[assembly: AssemblyLicenseMetadata("LicenseUrl", "https://www.gnu.org/licenses/gpl-3.0.txt")]
[assembly: AssemblyLicenseMetadata("SourceRepository", "https://github.com/TsukimiYM/WarOnTheSeaTrainer")]
[assembly: AssemblyLicenseMetadata("ComplianceNotice", "This assembly is licensed under GNU GPL v3.0 with a Host Application Linking Exception. Any redistributed modification or derivative work based on this binary or its decompiled source must preserve copyright notices and be released with full corresponding source code under GNU GPL v3.0.")]

namespace WotsTrainer109A
{
    [AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
    internal sealed class AssemblyLicenseMetadataAttribute : Attribute
    {
        private readonly string key;
        private readonly string value;

        public string Key { get { return key; } }
        public string Value { get { return value; } }

        public AssemblyLicenseMetadataAttribute(string key, string value)
        {
            this.key = key;
            this.value = value;
        }
    }

    internal static class LicenseNotice
    {
        public const string Author = "TsukimiYM";
        public const string Copyright = "Copyright (C) 2026 TsukimiYM";
        public const string SpdxId = "GPL-3.0-only";
        public const string LicenseException = "Host Application Linking Exception (GPLv3 Section 7)";
        public const string SourceRepository = "https://github.com/TsukimiYM/WarOnTheSeaTrainer";
        public const string ComplianceNotice = "Licensed under GNU GPL v3.0 with Host Application Linking Exception. Redistributed modifications or derivative works based on this binary or its decompiled source must preserve attribution and release full corresponding source code under GNU GPL v3.0.";
        public const string StartupBanner = "Copyright (C) 2026 TsukimiYM | License: GNU GPL v3.0 + Host Application Linking Exception | Source: https://github.com/TsukimiYM/WarOnTheSeaTrainer";
    }
}
