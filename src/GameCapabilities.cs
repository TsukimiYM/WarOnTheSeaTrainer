using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using System.Security.Cryptography;
using System.Text;
using HarmonyLib;

namespace WotsExtendedTrainer
{
    internal enum GameBuildKind
    {
        Unverified = 0,
        VerifiedSteamVanilla = 1
    }

    internal enum ModuleId
    {
        InputIsolation = 0,
        CampaignLifecycle = 1,
        CampaignOverlay = 2,
        ManualAimLead = 3,
        BasicCampaignTools = 4,
        BasicCombatTools = 5,
        SaveAndBattleBridge = 6,
        PortShips = 7,
        CarrierEditor = 8,
        CarrierCooldown = 9,
        CarrierWeather = 10,
        ManualDispersion = 11,
        BaseAirSuppression = 12,
        BaseAircraft = 13,
        AircraftRegistry = 14
    }

    internal sealed class CapabilityStatus
    {
        internal readonly bool Supported;
        internal readonly bool HighRisk;
        internal readonly string Reason;

        internal CapabilityStatus(bool supported, bool highRisk, string reason)
        {
            Supported = supported;
            HighRisk = highRisk;
            Reason = reason ?? String.Empty;
        }
    }

    internal sealed class CapabilityReport
    {
        private readonly Dictionary<ModuleId, CapabilityStatus> statuses;

        internal GameBuildKind BuildKind { get; private set; }
        internal string AssemblyHash { get; private set; }
        internal bool IsVerifiedBuild { get { return BuildKind == GameBuildKind.VerifiedSteamVanilla; } }

        internal CapabilityReport(
            GameBuildKind buildKind,
            string assemblyHash,
            Dictionary<ModuleId, CapabilityStatus> statuses)
        {
            BuildKind = buildKind;
            AssemblyHash = assemblyHash ?? String.Empty;
            this.statuses = statuses;
        }

        internal CapabilityStatus Get(ModuleId id)
        {
            CapabilityStatus status;
            return statuses.TryGetValue(id, out status)
                ? status
                : new CapabilityStatus(false, true, "未检测的模块。");
        }

        internal bool IsSupported(ModuleId id)
        {
            return Get(id).Supported;
        }

        internal string BuildLabel()
        {
            return BuildKind == GameBuildKind.VerifiedSteamVanilla ? "Steam 原版" : "未验证构建";
        }

        internal string FormatSummary()
        {
            string shortHash = AssemblyHash.Length >= 12 ? AssemblyHash.Substring(0, 12) : AssemblyHash;
            return BuildLabel() + " (" + shortHash + ")";
        }
    }

    internal static class MethodFingerprint
    {
        internal static string Compute(MethodBase method)
        {
            if (method == null) return null;
            try
            {
                MethodBody body = method.GetMethodBody();
                if (body == null) return null;
                List<CodeInstruction> instructions = PatchProcessor.GetOriginalInstructions(method, null);
                if (instructions == null || instructions.Count == 0) return null;

                var sb = new StringBuilder(instructions.Count * 48);
                if (!AppendMethodSignature(sb, method)) return null;
                AppendLocals(sb, body);
                AppendExceptionClauses(sb, body);

                var labelMap = new Dictionary<Label, int>();
                for (int i = 0; i < instructions.Count; i++)
                {
                    List<Label> labels = instructions[i].labels;
                    if (labels == null) continue;
                    for (int l = 0; l < labels.Count; l++)
                        labelMap[labels[l]] = i;
                }

                sb.Append("INS|").Append(instructions.Count.ToString(CultureInfo.InvariantCulture)).Append('\n');
                for (int i = 0; i < instructions.Count; i++)
                {
                    CodeInstruction ins = instructions[i];
                    if (ins == null) return null;
                    List<ExceptionBlock> blocks = ins.blocks;
                    if (blocks != null)
                    {
                        for (int b = 0; b < blocks.Count; b++)
                        {
                            ExceptionBlock blk = blocks[b];
                            if (blk == null) continue;
                            sb.Append("BLK|").Append(i.ToString(CultureInfo.InvariantCulture))
                                .Append('|').Append(((int)blk.blockType).ToString(CultureInfo.InvariantCulture))
                                .Append('|').Append(FormatType(blk.catchType)).Append('\n');
                        }
                    }
                    if (!AppendInstruction(sb, ins, labelMap)) return null;
                }

                using (var sha = SHA256.Create())
                {
                    byte[] digest = sha.ComputeHash(Encoding.UTF8.GetBytes(sb.ToString()));
                    return BitConverter.ToString(digest).Replace("-", String.Empty);
                }
            }
            catch
            {
                return null;
            }
        }

        internal static bool Matches(MethodBase method, string expectedSha256)
        {
            if (method == null || String.IsNullOrEmpty(expectedSha256)) return false;
            string actual = Compute(method);
            return !String.IsNullOrEmpty(actual) &&
                   String.Equals(actual, expectedSha256, StringComparison.OrdinalIgnoreCase);
        }

        private static bool AppendMethodSignature(StringBuilder sb, MethodBase method)
        {
            MethodInfo mi = method as MethodInfo;
            Type returnType = mi != null ? mi.ReturnType : typeof(void);
            int genericArity = method.IsGenericMethod ? method.GetGenericArguments().Length : 0;
            ParameterInfo[] parameters = method.GetParameters();

            sb.Append("SIG|")
                .Append(method.IsStatic ? 'S' : 'I').Append('|')
                .Append(((int)method.CallingConvention).ToString(CultureInfo.InvariantCulture)).Append('|')
                .Append(FormatType(method.DeclaringType)).Append('|')
                .Append(method.Name).Append('|')
                .Append(genericArity.ToString(CultureInfo.InvariantCulture)).Append('|')
                .Append(FormatType(returnType)).Append('|')
                .Append(parameters.Length.ToString(CultureInfo.InvariantCulture));
            for (int i = 0; i < parameters.Length; i++)
                sb.Append('|').Append(FormatType(parameters[i].ParameterType));
            sb.Append('\n');
            return true;
        }

        private static void AppendLocals(StringBuilder sb, MethodBody body)
        {
            IList<LocalVariableInfo> locals = body.LocalVariables;
            int count = locals == null ? 0 : locals.Count;
            sb.Append("LOCALS|")
                .Append(body.InitLocals ? '1' : '0').Append('|')
                .Append(count.ToString(CultureInfo.InvariantCulture)).Append('\n');
            for (int i = 0; i < count; i++)
            {
                LocalVariableInfo local = locals[i];
                sb.Append("L|")
                    .Append(local.LocalIndex.ToString(CultureInfo.InvariantCulture)).Append('|')
                    .Append(local.IsPinned ? 'P' : 'N').Append('|')
                    .Append(FormatType(local.LocalType)).Append('\n');
            }
        }

        private static void AppendExceptionClauses(StringBuilder sb, MethodBody body)
        {
            IList<ExceptionHandlingClause> clauses = body.ExceptionHandlingClauses;
            int count = clauses == null ? 0 : clauses.Count;
            sb.Append("EH|").Append(count.ToString(CultureInfo.InvariantCulture)).Append('\n');
            for (int i = 0; i < count; i++)
            {
                ExceptionHandlingClause clause = clauses[i];
                Type catchType = clause.Flags == ExceptionHandlingClauseOptions.Clause ? clause.CatchType : null;
                sb.Append("EHC|")
                    .Append(((int)clause.Flags).ToString(CultureInfo.InvariantCulture)).Append('|')
                    .Append(FormatType(catchType)).Append('\n');
            }
        }

        private static bool AppendInstruction(StringBuilder sb, CodeInstruction ins, Dictionary<Label, int> labelMap)
        {
            OpCode op = ins.opcode;
            int localIndex;
            if (GameCapabilities.IsLocalLoad(ins, out localIndex))
            {
                sb.Append("ldloc V").Append(localIndex.ToString(CultureInfo.InvariantCulture)).Append('\n');
                return true;
            }
            if (GameCapabilities.IsLocalStore(ins, out localIndex))
            {
                sb.Append("stloc V").Append(localIndex.ToString(CultureInfo.InvariantCulture)).Append('\n');
                return true;
            }
            if (op == OpCodes.Ldloca_S || op == OpCodes.Ldloca)
            {
                if (!GameCapabilities.TryGetLocalIndex(ins, out localIndex)) return false;
                sb.Append("ldloca V").Append(localIndex.ToString(CultureInfo.InvariantCulture)).Append('\n');
                return true;
            }

            int argIndex;
            if (op == OpCodes.Ldarg_0 || op == OpCodes.Ldarg_1 || op == OpCodes.Ldarg_2 ||
                op == OpCodes.Ldarg_3 || op == OpCodes.Ldarg_S || op == OpCodes.Ldarg)
            {
                if (!GameCapabilities.TryGetArgIndex(ins, out argIndex)) return false;
                sb.Append("ldarg A").Append(argIndex.ToString(CultureInfo.InvariantCulture)).Append('\n');
                return true;
            }
            if (op == OpCodes.Starg_S || op == OpCodes.Starg)
            {
                if (!GameCapabilities.TryGetArgIndex(ins, out argIndex)) return false;
                sb.Append("starg A").Append(argIndex.ToString(CultureInfo.InvariantCulture)).Append('\n');
                return true;
            }
            if (op == OpCodes.Ldarga_S || op == OpCodes.Ldarga)
            {
                if (!GameCapabilities.TryGetArgIndex(ins, out argIndex)) return false;
                sb.Append("ldarga A").Append(argIndex.ToString(CultureInfo.InvariantCulture)).Append('\n');
                return true;
            }

            int i4Value;
            if (TryGetLdcI4Value(ins, out i4Value))
            {
                sb.Append("ldc.i4 ").Append(i4Value.ToString(CultureInfo.InvariantCulture)).Append('\n');
                return true;
            }

            switch (op.OperandType)
            {
                case OperandType.InlineNone:
                    sb.Append(op.Name).Append('\n');
                    return true;

                case OperandType.ShortInlineI:
                    if (ins.operand == null) return false;
                    sb.Append(op.Name).Append(' ')
                        .Append(Convert.ToInt32(ins.operand, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture))
                        .Append('\n');
                    return true;

                case OperandType.InlineI8:
                    if (ins.operand == null) return false;
                    sb.Append("ldc.i8 ")
                        .Append(Convert.ToInt64(ins.operand, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture))
                        .Append('\n');
                    return true;

                case OperandType.ShortInlineR:
                    if (ins.operand == null) return false;
                    sb.Append("ldc.r4 ").Append(LittleEndianHex(BitConverter.GetBytes(Convert.ToSingle(ins.operand, CultureInfo.InvariantCulture)))).Append('\n');
                    return true;

                case OperandType.InlineR:
                    if (ins.operand == null) return false;
                    sb.Append("ldc.r8 ").Append(LittleEndianHex(BitConverter.GetBytes(Convert.ToDouble(ins.operand, CultureInfo.InvariantCulture)))).Append('\n');
                    return true;

                case OperandType.InlineString:
                {
                    string s = ins.operand as string;
                    if (s == null) sb.Append("ldstr <null>\n");
                    else sb.Append("ldstr ").Append(s.Length.ToString(CultureInfo.InvariantCulture)).Append(':').Append(s).Append('\n');
                    return true;
                }

                case OperandType.ShortInlineBrTarget:
                case OperandType.InlineBrTarget:
                {
                    if (!(ins.operand is Label)) return false;
                    int target;
                    if (!labelMap.TryGetValue((Label)ins.operand, out target)) return false;
                    string opName = op.Name;
                    if (opName.EndsWith(".s", StringComparison.Ordinal))
                        opName = opName.Substring(0, opName.Length - 2);
                    sb.Append(opName).Append(" T").Append(target.ToString(CultureInfo.InvariantCulture)).Append('\n');
                    return true;
                }

                case OperandType.InlineSwitch:
                {
                    Label[] targets = ins.operand as Label[];
                    if (targets == null) return false;
                    sb.Append("switch [");
                    for (int t = 0; t < targets.Length; t++)
                    {
                        int target;
                        if (!labelMap.TryGetValue(targets[t], out target)) return false;
                        if (t > 0) sb.Append(',');
                        sb.Append('T').Append(target.ToString(CultureInfo.InvariantCulture));
                    }
                    sb.Append("]\n");
                    return true;
                }

                case OperandType.InlineMethod:
                    return AppendMemberOperand(sb, op.Name, ins.operand as MethodBase);

                case OperandType.InlineField:
                    return AppendFieldOperand(sb, op.Name, ins.operand as FieldInfo);

                case OperandType.InlineType:
                {
                    Type ty = ins.operand as Type;
                    if (ty == null) return false;
                    sb.Append(op.Name).Append(" T:").Append(FormatType(ty)).Append('\n');
                    return true;
                }

                case OperandType.InlineTok:
                    if (ins.operand is MethodBase) return AppendMemberOperand(sb, op.Name, (MethodBase)ins.operand);
                    if (ins.operand is FieldInfo) return AppendFieldOperand(sb, op.Name, (FieldInfo)ins.operand);
                    if (ins.operand is Type)
                    {
                        sb.Append(op.Name).Append(" T:").Append(FormatType((Type)ins.operand)).Append('\n');
                        return true;
                    }
                    return false;

                default:
                    return false;
            }
        }

        private static bool TryGetLdcI4Value(CodeInstruction ins, out int value)
        {
            OpCode op = ins.opcode;
            if (op == OpCodes.Ldc_I4_M1) { value = -1; return true; }
            if (op == OpCodes.Ldc_I4_0) { value = 0; return true; }
            if (op == OpCodes.Ldc_I4_1) { value = 1; return true; }
            if (op == OpCodes.Ldc_I4_2) { value = 2; return true; }
            if (op == OpCodes.Ldc_I4_3) { value = 3; return true; }
            if (op == OpCodes.Ldc_I4_4) { value = 4; return true; }
            if (op == OpCodes.Ldc_I4_5) { value = 5; return true; }
            if (op == OpCodes.Ldc_I4_6) { value = 6; return true; }
            if (op == OpCodes.Ldc_I4_7) { value = 7; return true; }
            if (op == OpCodes.Ldc_I4_8) { value = 8; return true; }
            if (op == OpCodes.Ldc_I4_S || op == OpCodes.Ldc_I4)
            {
                if (ins.operand == null) { value = 0; return false; }
                value = Convert.ToInt32(ins.operand, CultureInfo.InvariantCulture);
                return true;
            }
            value = 0;
            return false;
        }

        private static bool AppendMemberOperand(StringBuilder sb, string opName, MethodBase mb)
        {
            if (mb == null) return false;
            MethodInfo mi = mb as MethodInfo;
            Type ret = mi != null ? mi.ReturnType : typeof(void);
            sb.Append(opName).Append(" M:")
                .Append(mb.IsStatic ? 'S' : 'I').Append(':')
                .Append(((int)mb.CallingConvention).ToString(CultureInfo.InvariantCulture)).Append(':')
                .Append(FormatType(mb.DeclaringType)).Append("::")
                .Append(mb.Name);
            if (mb.IsGenericMethod)
            {
                Type[] gargs = mb.GetGenericArguments();
                sb.Append('<');
                for (int i = 0; i < gargs.Length; i++)
                {
                    if (i > 0) sb.Append(',');
                    sb.Append(FormatType(gargs[i]));
                }
                sb.Append('>');
            }
            ParameterInfo[] parameters = mb.GetParameters();
            sb.Append('(');
            for (int i = 0; i < parameters.Length; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(FormatType(parameters[i].ParameterType));
            }
            sb.Append(")->(").Append(FormatType(ret)).Append(")\n");
            return true;
        }

        private static bool AppendFieldOperand(StringBuilder sb, string opName, FieldInfo fi)
        {
            if (fi == null) return false;
            sb.Append(opName).Append(" F:")
                .Append(fi.IsStatic ? 'S' : 'I').Append(':')
                .Append(FormatType(fi.DeclaringType)).Append("::")
                .Append(fi.Name).Append(':')
                .Append(FormatType(fi.FieldType)).Append('\n');
            return true;
        }

        private static string LittleEndianHex(byte[] bytes)
        {
            if (!BitConverter.IsLittleEndian) Array.Reverse(bytes);
            return BitConverter.ToString(bytes).Replace("-", String.Empty);
        }

        internal static string FormatType(Type t)
        {
            if (t == null) return "<null>";
            if (t.IsByRef) return FormatType(t.GetElementType()) + "&";
            if (t.IsPointer) return FormatType(t.GetElementType()) + "*";
            if (t.IsArray)
            {
                Type elem = t.GetElementType();
                int rank = t.GetArrayRank();
                string suffix = rank == 1
                    ? (elem != null && t == elem.MakeArrayType() ? "[]" : "[*]")
                    : "[" + new String(',', rank - 1) + "]";
                return FormatType(elem) + suffix;
            }
            if (t.IsGenericParameter)
            {
                return (t.DeclaringMethod != null ? "!!" : "!") +
                       t.GenericParameterPosition.ToString(CultureInfo.InvariantCulture);
            }
            if (t.IsGenericType)
            {
                Type def = t.IsGenericTypeDefinition ? t : t.GetGenericTypeDefinition();
                Type[] args = t.GetGenericArguments();
                var sb = new StringBuilder();
                sb.Append(FormatSimpleTypeName(def)).Append('<');
                for (int i = 0; i < args.Length; i++)
                {
                    if (i > 0) sb.Append(',');
                    sb.Append(FormatType(args[i]));
                }
                sb.Append('>');
                return sb.ToString();
            }
            return FormatSimpleTypeName(t);
        }

        private static string FormatSimpleTypeName(Type t)
        {
            if (t == null) return "<null>";
            if (t.IsNested && t.DeclaringType != null)
                return FormatSimpleTypeName(t.DeclaringType) + "+" + t.Name;
            return String.IsNullOrEmpty(t.Namespace) ? t.Name : t.Namespace + "." + t.Name;
        }
    }

    internal static class GameCapabilities
    {
        internal const string SteamVanillaVerifiedHash = "A51D4F345EF4EB6CA49D5C1DA489B963E50C7BD8D0196F20755B562F4D46BC9C";

        private const BindingFlags AnyMember = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

        private static readonly Dictionary<string, string> VanillaMethodFingerprints = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "EngagementData.CreateUnitGroup", "24F85387A405EF01DA1CC73710E34BEF2F85DD4C9A72C42C8143A89EE6DB4259" },
            { "CampaignInterface.RemoveHighlightedShips", "C0FF20CB6A2F123D59ADDA1C881A54AEDDC47C162A9BD83E55D04F783E0BF9DA" },
            { "CampaignInterface.OpenCreateAirStrike", "D846EB8BB9D55199DA203935026BD3D1779C1E8CA59289F818287736D9B348D4" },
            { "CampaignInterface.GetIndexOfFirstShipWithAircraft", "A8237A464B4314B1B045ED5ED582A1CB48F6CF974E3F150CC52C3719E4B507D5" },
            { "CampaignInterface.LaunchFirstIndexFound", "C070E661069728B8F3F83C55BE2B820B2D5C27D3B665A2A9EA46B00691F484C6" },
            { "CampaignManager.SetAircraftReturnedToShip", "C2FAB3DB742D3FC58B35565665BB9B77A346CB26C3C64326E6916F30CC28C600" },
            { "CampaignManager.GetShipAircraftAlreadyInAir", "238125E4267695EC7D2E72F5AB1CEC9D58C940D863430B8DD0DA1437CD035E66" },
            { "ResupplyShips.ResetAircraft", "5518DF06B6A21BDDD70E896935625CEAE2CCE76EA92196D4B9BF38766F8CE1D1" },
            { "ResupplyShips.GetShipAircraftCost", "11A7DB28441E2BC51740B36E434D1EA37019B073FE7C212E9F0B92F4AD524549" },
            { "ResupplyShips.NumberOfMissingAircraftOnShip", "EBCDD154E1F7826FEAF3AF4A3D507AFC587411B7B9C2BD013072C72022A82B7F" },
            { "SummaryStats.CreateOwnedShipsList", "6854866E6CA9E08BFF87EFD25F1C3295133B2F1C341A8D0C788B23B7C213361A" },
            { "AutoPlayerManager.LaunchAutoScout", "A115C36C47EFE68FCDE94C18A12D25838F6887200906DA8FBF207CE41C14306F" }
        };

        internal static CapabilityReport Detect(Assembly gameAssembly = null, string hashOverride = null)
        {
            if (gameAssembly == null) gameAssembly = typeof(CampaignManager).Assembly;
            string hash = String.IsNullOrEmpty(hashOverride)
                ? ComputeAssemblyHash(gameAssembly)
                : hashOverride.ToUpperInvariant();

            GameBuildKind buildKind = String.Equals(hash, SteamVanillaVerifiedHash, StringComparison.OrdinalIgnoreCase)
                ? GameBuildKind.VerifiedSteamVanilla
                : GameBuildKind.Unverified;

            var statuses = new Dictionary<ModuleId, CapabilityStatus>();
            statuses[ModuleId.InputIsolation] = SafeProbe(delegate { return ProbeInputIsolation(gameAssembly); }, false);
            statuses[ModuleId.CampaignLifecycle] = SafeProbe(delegate { return ProbeCampaignLifecycle(gameAssembly); }, false);
            statuses[ModuleId.BaseAirSuppression] = SafeProbe(delegate { return ProbeBaseAirSuppression(gameAssembly); }, false);
            statuses[ModuleId.AircraftRegistry] = SafeProbe(delegate { return ProbeAircraftRegistry(gameAssembly); }, false);
            statuses[ModuleId.BaseAircraft] = SafeProbe(delegate { return ProbeBaseAircraft(gameAssembly); }, false);
            statuses[ModuleId.CampaignOverlay] = SafeProbe(delegate { return ProbeCampaignOverlay(gameAssembly); }, false);
            statuses[ModuleId.ManualAimLead] = SafeProbe(delegate { return ProbeManualAimLead(gameAssembly); }, false);
            statuses[ModuleId.BasicCampaignTools] = SafeProbe(delegate { return ProbeBasicCampaignTools(gameAssembly); }, false);
            statuses[ModuleId.BasicCombatTools] = SafeProbe(delegate { return ProbeBasicCombatTools(gameAssembly); }, false);

            AddHighRiskModules(statuses, gameAssembly);
            return new CapabilityReport(buildKind, hash, statuses);
        }

        private static CapabilityStatus SafeProbe(Func<CapabilityStatus> probe, bool highRisk)
        {
            try
            {
                return probe();
            }
            catch (Exception error)
            {
                return Fail(highRisk, "能力探测异常：" + error.Message);
            }
        }

        private static void AddHighRiskModules(Dictionary<ModuleId, CapabilityStatus> statuses, Assembly asm)
        {
            CapabilityStatus bridge = SafeProbe(delegate { return ProbeSaveAndBattleBridge(asm); }, true);
            statuses[ModuleId.SaveAndBattleBridge] = bridge;
            if (!bridge.Supported)
            {
                string depReason = "依赖 SaveAndBattleBridge 未通过：" + bridge.Reason;
                statuses[ModuleId.PortShips] = Fail(true, depReason);
                statuses[ModuleId.CarrierEditor] = Fail(true, depReason);
            }
            else
            {
                statuses[ModuleId.PortShips] = SafeProbe(delegate { return ProbePortShips(asm); }, true);
                statuses[ModuleId.CarrierEditor] = SafeProbe(delegate { return ProbeCarrierEditor(asm); }, true);
            }

            statuses[ModuleId.CarrierCooldown] = SafeProbe(delegate { return ProbeCarrierCooldown(asm); }, true);
            statuses[ModuleId.CarrierWeather] = SafeProbe(delegate { return ProbeCarrierWeather(asm); }, true);
            statuses[ModuleId.ManualDispersion] = SafeProbe(delegate { return ProbeManualDispersion(asm); }, true);
        }

        private static CapabilityStatus ProbeSaveAndBattleBridge(Assembly asm)
        {
            MethodInfo createGroup = FindMethod(asm, "EngagementData", "CreateUnitGroup", new[] { "UnitGroupData" });
            if (FindMethod(asm, "CampaignManager", "GetCampaignDataString", new string[0]) == null ||
                FindMethod(asm, "CampaignManager", "LoadCampaign", new[] { "System.String" }) == null ||
                FindMethod(asm, "CampaignManager", "GenerateUnitGroupData",
                    new[] { "WorldMapStrategyKit.GameObjectAnimator", "UnityEngine.Vector3", "System.Single", "System.Single", "System.Int32" }) == null ||
                FindMethod(asm, "Utilities", "GetShipDisplayName", new[] { "System.String", "System.String", "System.Int32" }) == null ||
                createGroup == null ||
                FindMethod(asm, "PrefabBuilder", "ApplyMaterials", new[] { "UnitType", "Faction" }) == null ||
                !HasField(asm, "UnitGroupData", "unitPrefabs") ||
                !HasField(asm, "UnitGroupData", "unitNames") ||
                !HasField(asm, "UnitGroupData", "unitInstances"))
                return Fail(true, "缺少存档与战斗编组桥接方法或 UnitGroupData 字段。");

            int callIndex;
            int localIndex;
            if (!GamePatches.TryResolveCreateUnitGroupSite(createGroup, out callIndex, out localIndex))
                return Fail(true, "EngagementData.CreateUnitGroup 编组循环挂点或索引局部槽位不匹配。");

            if (!MatchesBaseline(createGroup, "EngagementData.CreateUnitGroup"))
                return Fail(true, "EngagementData.CreateUnitGroup 结构指纹不匹配。");

            return Ok(true);
        }

        private static CapabilityStatus ProbePortShips(Assembly asm)
        {
            MethodInfo removeHighlighted = FindMethod(asm, "CampaignInterface", "RemoveHighlightedShips", new string[0]);
            MethodInfo displayUnitRef = FindMethod(asm, "UnitReference", "DisplayUnitReference", new[] { "System.String", "UnitType" });
            MethodInfo populatePulldowns = FindMethod(asm, "UnitReference", "PopulateUnitReferencePulldowns", new string[0]);
            MethodInfo disbandTaskForce = FindMethod(asm, "CampaignInterface", "DisbandTaskForce", new[] { "System.Boolean" });
            MethodInfo destroyMobile = FindMethod(asm, "CampaignInterface", "DestroyMapMobileObject", new[] { "WorldMapStrategyKit.GameObjectAnimator" });
            MethodInfo checkRepaired = FindMethod(asm, "CampaignManager", "CheckRepairedShips", new string[0]);
            MethodInfo getUnitNationIndex = FindMethod(asm, "Utilities", "GetUnitNationIndex", new[] { "Unit" });
            MethodInfo getUnitNation = FindMethod(asm, "Utilities", "GetUnitNation", new[] { "System.String" });
            MethodInfo getShipResourceCost = FindMethod(asm, "ResupplyShips", "GetShipResourceCost", new[] { "System.Int32", "MobileMapObject" });

            if (FindMethod(asm, "CampaignInterface", "SetLocationPanelData", new[] { "WorldMapStrategyKit.GameObjectAnimator" }) == null ||
                FindMethod(asm, "CampaignInterface", "OpenCreateTaskForce", new string[0]) == null ||
                FindMethod(asm, "CampaignInterface", "AddShipUI", new[] { "System.Boolean" }) == null ||
                FindMethod(asm, "CampaignInterface", "ToggleAddShipUI", new string[0]) == null ||
                FindMethod(asm, "CampaignInterface", "AddShipToTaskForce", new[] { "System.Boolean" }) == null ||
                FindMethod(asm, "CampaignInterface", "CheckSufficientCommandPoints", new string[0]) == null ||
                FindMethod(asm, "CampaignInterface", "PlayerDoneNewTaskForce", new string[0]) == null ||
                FindMethod(asm, "CampaignInterface", "ClearNewGroupData", new[] { "MobileMapObject" }) == null ||
                FindMethod(asm, "CampaignInterface", "RefundUnpurchasedShips", new string[0]) == null ||
                removeHighlighted == null ||
                FindMethod(asm, "CampaignInterface", "SetPurchaseCost", new string[0]) == null ||
                FindMethod(asm, "CampaignInterface", "SelectMapObject", new[] { "WorldMapStrategyKit.GameObjectAnimator" }) == null ||
                disbandTaskForce == null ||
                destroyMobile == null ||
                checkRepaired == null ||
                FindMethod(asm, "UnitReference", "SetNamesInClassList", new[] { "System.Int32" }) == null ||
                displayUnitRef == null ||
                FindMethod(asm, "UnitReference", "PopulateUnitPulldown",
                    new[] { "System.Collections.Generic.List`1<System.String>", "System.Collections.Generic.Dictionary`2<System.String,UnitListData>", "UnityEngine.UI.Dropdown" }) == null ||
                populatePulldowns == null ||
                FindMethod(asm, "EngagementManager", "BuildUnitDictionaries", new string[0]) == null ||
                FindMethod(asm, "CampaignData", "InitialiseCampaignData", new[] { "System.String" }) == null ||
                getUnitNationIndex == null ||
                getUnitNation == null ||
                getShipResourceCost == null ||
                typeof(UnityEngine.UI.Dropdown).GetField("m_Value", AnyMember) == null)
                return Fail(true, "缺少港口自由加船所需目标或 Dropdown.m_Value。");

            var mismatched = new List<string>();
            if (CountFieldLoads(populatePulldowns, "EngagementManager", "unitSeaDictionary") != 1 ||
                CountFieldLoads(populatePulldowns, "EngagementManager", "unitSeaOrderList") != 6)
                mismatched.Add("UnitReference.PopulateUnitReferencePulldowns");

            if (CountFieldLoads(displayUnitRef, "EngagementManager", "unitSeaDictionary") != 2 ||
                CountMethodCalls(displayUnitRef, OpCodes.Callvirt, "CampaignManager", "IsShipPlayerNation", 1) != 1 ||
                CountMethodCalls(displayUnitRef, OpCodes.Call, "UnitReference", "IsShipClassAvailable", 1) != 1)
                mismatched.Add("UnitReference.DisplayUnitReference");

            int costIndex;
            int refundLocal;
            if (CountFieldLoads(removeHighlighted, "EngagementManager", "unitSeaDictionary") != 1 ||
                !PortShips.TryResolveRefundSite(removeHighlighted, out costIndex, out refundLocal) ||
                !MatchesBaseline(removeHighlighted, "CampaignInterface.RemoveHighlightedShips"))
                mismatched.Add("CampaignInterface.RemoveHighlightedShips");

            if (CountFieldLoads(getUnitNation, "EngagementManager", "unitSeaDictionary") != 2)
                mismatched.Add("Utilities.GetUnitNation");

            if (CountFieldLoads(disbandTaskForce, "EngagementManager", "unitSeaDictionary") != 1)
                mismatched.Add("CampaignInterface.DisbandTaskForce");
            if (CountFieldLoads(destroyMobile, "EngagementManager", "unitSeaDictionary") != 1)
                mismatched.Add("CampaignInterface.DestroyMapMobileObject");
            if (CountFieldLoads(checkRepaired, "EngagementManager", "unitSeaDictionary") != 1)
                mismatched.Add("CampaignManager.CheckRepairedShips");
            if (CountFieldLoads(getUnitNationIndex, "EngagementManager", "unitSeaDictionary") != 1)
                mismatched.Add("Utilities.GetUnitNationIndex");
            if (CountFieldLoads(getShipResourceCost, "EngagementManager", "unitSeaDictionary") != 1)
                mismatched.Add("ResupplyShips.GetShipResourceCost");

            if (mismatched.Count > 0)
                return Fail(true, "港口自由加船目标方法 IL 校验失败：" + String.Join(", ", mismatched.ToArray()));

            return Ok(true);
        }

        private static CapabilityStatus ProbeCarrierEditor(Assembly asm)
        {
            if (!HasField(asm, "UnitData", "aircraftOnBoard") ||
                !HasField(asm, "UnitData", "aircraftTotal"))
                return Fail(true, "缺少 UnitData 载机字段。");

            var targets = new[]
            {
                new CarrierTargetSpec("CampaignInterface.OpenCreateAirStrike", "CampaignInterface", "OpenCreateAirStrike", new string[0], 3, 0),
                new CarrierTargetSpec("CampaignInterface.GetIndexOfFirstShipWithAircraft", "CampaignInterface", "GetIndexOfFirstShipWithAircraft", new[] { "MobileMapObject" }, 1, 0),
                new CarrierTargetSpec("CampaignInterface.LaunchFirstIndexFound", "CampaignInterface", "LaunchFirstIndexFound", new[] { "MobileMapObject" }, 1, 0),
                new CarrierTargetSpec("CampaignManager.SetAircraftReturnedToShip", "CampaignManager", "SetAircraftReturnedToShip", new[] { "MobileMapObject", "MobileMapObject", "System.Boolean" }, 1, 1),
                new CarrierTargetSpec("CampaignManager.GetShipAircraftAlreadyInAir", "CampaignManager", "GetShipAircraftAlreadyInAir", new[] { "System.String", "System.Int32", "System.Int32" }, 1, 0),
                new CarrierTargetSpec("ResupplyShips.ResetAircraft", "ResupplyShips", "ResetAircraft", new[] { "MobileMapObject" }, 0, 1),
                new CarrierTargetSpec("ResupplyShips.GetShipAircraftCost", "ResupplyShips", "GetShipAircraftCost", new[] { "System.Int32", "MobileMapObject" }, 1, 1),
                new CarrierTargetSpec("ResupplyShips.NumberOfMissingAircraftOnShip", "ResupplyShips", "NumberOfMissingAircraftOnShip", new[] { "MobileMapObject", "System.Int32" }, 0, 2),
                new CarrierTargetSpec("SummaryStats.CreateOwnedShipsList", "SummaryStats", "CreateOwnedShipsList", new string[0], 0, 1),
                new CarrierTargetSpec("AutoPlayerManager.LaunchAutoScout", "AutoPlayerManager", "LaunchAutoScout", new[] { "System.String" }, 1, 0)
            };

            var missing = new List<string>();
            var mismatched = new List<string>();
            for (int i = 0; i < targets.Length; i++)
            {
                CarrierTargetSpec spec = targets[i];
                MethodInfo method = FindMethod(asm, spec.TypeName, spec.MethodName, spec.ParamTypes);
                if (method == null)
                {
                    missing.Add(spec.Key);
                    continue;
                }
                int typesReads = CountFieldLoads(method, "UnitData", "aircraftOnBoard");
                int capacityReads = CountFieldLoads(method, "UnitData", "aircraftTotal");
                if (typesReads != spec.TypesReads || capacityReads != spec.CapacityReads ||
                    !MatchesBaseline(method, spec.Key))
                {
                    mismatched.Add(spec.Key);
                }
            }

            if (missing.Count > 0)
                return Fail(true, "缺少航母载机编辑目标方法：" + String.Join(", ", missing.ToArray()));
            if (mismatched.Count > 0)
                return Fail(true, "航母载机编辑目标方法结构指纹或字段访问不匹配：" + String.Join(", ", mismatched.ToArray()));

            return Ok(true);
        }

        private sealed class CarrierTargetSpec
        {
            internal readonly string Key;
            internal readonly string TypeName;
            internal readonly string MethodName;
            internal readonly string[] ParamTypes;
            internal readonly int TypesReads;
            internal readonly int CapacityReads;

            internal CarrierTargetSpec(string key, string typeName, string methodName, string[] paramTypes, int typesReads, int capacityReads)
            {
                Key = key;
                TypeName = typeName;
                MethodName = methodName;
                ParamTypes = paramTypes;
                TypesReads = typesReads;
                CapacityReads = capacityReads;
            }
        }

        private static CapabilityStatus ProbeCarrierCooldown(Assembly asm)
        {
            var preview = FindMethod(asm, "CampaignInterface", "SetAirStrikeDataText", new string[0]);
            var baseRecovery = FindMethod(asm, "CampaignManager", "SetAircraftReturnedToLocation",
                new[] { "MobileMapObject", "System.Int32", "System.Boolean" });
            var shipRecovery = FindMethod(asm, "CampaignManager", "SetAircraftReturnedToShip",
                new[] { "MobileMapObject", "MobileMapObject", "System.Boolean" });
            if (preview == null || baseRecovery == null || shipRecovery == null ||
                FindMethod(asm, "CampaignManager", "ApplyCooldownToAirLauncher",
                    new[] { "MapLocation", "MobileMapObject", "System.Int32", "MobileMapObject" }) == null ||
                FindMethod(asm, "CampaignManager", "GetMapLocationObject", new[] { "System.String" }) == null ||
                !HasField(asm, "Config", "aircraftLaunchPayloadCooldown") || !HasField(asm, "Config", "aircraftLandCooldown") ||
                !HasField(asm, "MapLocation", "aircraftCooldown") || !HasField(asm, "MapLocation", "currentFaction") ||
                !HasField(asm, "CampaignManager", "landMapLocations") || !HasField(asm, "CampaignManager", "playerMobile") ||
                !HasField(asm, "MobileMapObject", "type") || !HasField(asm, "MobileMapObject", "currentFaction") ||
                !HasField(asm, "MobileMapObject", "createdBy") || !HasField(asm, "MobileMapObject", "unitPrefabs") ||
                !HasField(asm, "MobileMapObject", "aircraftCooldown") || !HasField(asm, "UnitData", "aircraftOnBoard") ||
                !HasField(asm, "EngagementManager", "unitDataDictionary") || !HasField(asm, "CampaignInterface", "currentMapObject") ||
                !HasField(asm, "CampaignInterface", "isSelectingAircraftType") ||
                !HasField(asm, "WorldMapStrategyKit.GameObjectAnimator", "type") ||
                !HasField(asm, "WorldMapStrategyKit.GameObjectAnimator", "mobileMapObject"))
                return Fail(true, "Friendly air cooldown dependencies are unavailable.");

            if (CountFieldLoads(preview, "Config", "aircraftLaunchPayloadCooldown") != 1 ||
                CountFieldLoads(baseRecovery, "Config", "aircraftLandCooldown") != 1 ||
                CountMethodCalls(shipRecovery, OpCodes.Call, "UnityEngine.Vector2", "Distance", 2) != 1 ||
                CountFieldLoads(shipRecovery, "Config", "aircraftLandCooldown") != 2)
                return Fail(true, "Unexpected launch preview or recovery layout.");

            return Ok(true);
        }

        private static CapabilityStatus ProbeCarrierWeather(Assembly asm)
        {
            MethodInfo checkEndurance = FindMethod(asm, "CampaignManager", "CheckAirEndurance",
                new[] { "System.Collections.Generic.List`1<WorldMapStrategyKit.GameObjectAnimator>", "System.Boolean" });
            MethodInfo isOutside = FindMethod(asm, "CampaignManager", "IsOutsideAirOps", new string[0]);
            MethodInfo moveGoa = FindMethod(asm, "AutoPlayerManager", "MoveGoaToEscorted",
                new[] { "WorldMapStrategyKit.GameObjectAnimator" });
            MethodInfo checkNextWp = FindMethod(asm, "CampaignInterface", "CheckNextWaypoint",
                new[] { "WorldMapStrategyKit.GameObjectAnimator" });

            if (FindMethod(asm, "CampaignInterface", "CheckAirAllowed", new string[0]) == null ||
                checkEndurance == null || isOutside == null || moveGoa == null || checkNextWp == null ||
                FindMethod(asm, "CampaignManager", "GetGameObjectAnimatorContainingShip",
                    new[] { "System.Collections.Generic.List`1<WorldMapStrategyKit.GameObjectAnimator>", "System.String", "System.Int32" }) == null ||
                FindMethod(asm, "CampaignManager", "GetIndexOfShipInMobileMapObject",
                    new[] { "MobileMapObject", "System.String", "System.Int32" }) == null ||
                FindMethod(asm, "Utilities", "IsCarrier", new[] { "System.String" }) == null ||
                !HasField(asm, "CampaignData", "airOpHours"))
                return Fail(true, "缺少航母夜间起降所需字段或方法。");

            var mismatched = new List<string>();
            int insertAt;
            int localIndex;
            if (!CarrierWeather.TryResolveEnduranceSite(checkEndurance, out insertAt, out localIndex))
                mismatched.Add("CampaignManager.CheckAirEndurance");
            if (!CarrierWeather.TryResolveAirOpHoursSite(moveGoa, out insertAt))
                mismatched.Add("AutoPlayerManager.MoveGoaToEscorted");
            if (!CarrierWeather.TryResolveAirOpHoursSite(checkNextWp, out insertAt))
                mismatched.Add("CampaignInterface.CheckNextWaypoint");

            if (mismatched.Count > 0)
                return Fail(true, "航母夜间起降 IL 挂点不匹配：" + String.Join(", ", mismatched.ToArray()));

            return Ok(true);
        }

        private static CapabilityStatus ProbeManualDispersion(Assembly asm)
        {
            MethodInfo factory = FindMethod(asm, "WeaponMount", "SpawnAmmo",
                new[] { "System.Int32", "System.Int32", "System.Boolean", "System.Single" });
            MethodInfo iterator = factory == null ? null : AccessTools.EnumeratorMoveNext(factory);
            if (iterator == null ||
                !HasField(asm, "WeaponMount", "shellSpread") ||
                !HasField(asm, "WeaponMount", "elevationToFireOn") ||
                !HasField(asm, "WeaponMount", "interceptPoints") ||
                !HasField(asm, "WeaponMount", "v0") ||
                !HasField(asm, "WeaponMount", "mountFireAtPosition") ||
                !HasField(asm, "Config", "shellSpreadDeltaAngles") ||
                !HasField(asm, "AmmunitionMoveBallistic", "parentAmmunition") ||
                !HasField(asm, "Ammunition", "additionalV") ||
                !HasField(asm, "Ammunition", "shellType"))
                return Fail(true, "缺少手动射击精度下限所需字段或 WeaponMount.SpawnAmmo 状态机入口。");

            Type state = iterator.DeclaringType;
            FieldInfo mountField = state == null ? null : (state.GetField("$this", AnyMember) ?? state.GetField("<>4__this", AnyMember));
            FieldInfo indexField = state == null ? null : state.GetField("index", AnyMember);
            FieldInfo airTargetField = state == null ? null : state.GetField("airTarget", AnyMember);
            if (state == null ||
                mountField == null || mountField.FieldType == null || mountField.FieldType.FullName != "WeaponMount" ||
                indexField == null || indexField.FieldType != typeof(int) ||
                airTargetField == null || airTargetField.FieldType != typeof(bool))
                return Fail(true, "WeaponMount.SpawnAmmo 状态机字段或类型不符合预期。");

            MethodBody body;
            try { body = iterator.GetMethodBody(); }
            catch { return Fail(true, "无法读取 WeaponMount.SpawnAmmo 状态机方法体。"); }
            int ballisticLocals = 0;
            if (body != null && body.LocalVariables != null)
            {
                foreach (LocalVariableInfo local in body.LocalVariables)
                {
                    if (local.LocalType != null && local.LocalType.FullName == "AmmunitionMoveBallistic")
                        ballisticLocals++;
                }
            }
            if (ballisticLocals != 1)
                return Fail(true, "WeaponMount.SpawnAmmo 弹道局部变量数量不符合预期。");

            List<CodeInstruction> ops;
            try
            {
                ops = PatchProcessor.GetOriginalInstructions(iterator, null);
            }
            catch
            {
                return Fail(true, "无法读取 WeaponMount.SpawnAmmo 状态机 IL。");
            }
            int rotMatches = 0;
            for (int i = 0; i + 1 < ops.Count; i++)
            {
                MethodInfo m0 = ops[i].operand as MethodInfo;
                MethodInfo m1 = ops[i + 1].operand as MethodInfo;
                if ((ops[i].opcode == OpCodes.Call || ops[i].opcode == OpCodes.Callvirt) && m0 != null &&
                    m0.DeclaringType != null && m0.DeclaringType.FullName == "UnityEngine.Quaternion" && m0.Name == "Euler" &&
                    m0.GetParameters().Length == 1 && m0.GetParameters()[0].ParameterType.FullName == "UnityEngine.Vector3" &&
                    (ops[i + 1].opcode == OpCodes.Call || ops[i + 1].opcode == OpCodes.Callvirt) && m1 != null &&
                    m1.DeclaringType != null && m1.DeclaringType.FullName == "UnityEngine.Transform" && m1.Name == "set_rotation")
                {
                    rotMatches++;
                }
            }
            if (rotMatches != 1)
                return Fail(true, "WeaponMount.SpawnAmmo 炮弹旋转 IL 布局不匹配。");

            return Ok(true);
        }

        private static bool MatchesBaseline(MethodBase method, string key)
        {
            string expected;
            if (!VanillaMethodFingerprints.TryGetValue(key, out expected) || String.IsNullOrEmpty(expected))
                return false;
            return MethodFingerprint.Matches(method, expected);
        }

        internal static bool IsLocalLoad(CodeInstruction ins, out int index)
        {
            index = -1;
            if (ins == null) return false;
            OpCode op = ins.opcode;
            if (op == OpCodes.Ldloc_0) { index = 0; return true; }
            if (op == OpCodes.Ldloc_1) { index = 1; return true; }
            if (op == OpCodes.Ldloc_2) { index = 2; return true; }
            if (op == OpCodes.Ldloc_3) { index = 3; return true; }
            if (op == OpCodes.Ldloc_S || op == OpCodes.Ldloc)
                return TryGetOperandLocalIndex(ins.operand, out index);
            return false;
        }

        internal static bool IsLocalStore(CodeInstruction ins, out int index)
        {
            index = -1;
            if (ins == null) return false;
            OpCode op = ins.opcode;
            if (op == OpCodes.Stloc_0) { index = 0; return true; }
            if (op == OpCodes.Stloc_1) { index = 1; return true; }
            if (op == OpCodes.Stloc_2) { index = 2; return true; }
            if (op == OpCodes.Stloc_3) { index = 3; return true; }
            if (op == OpCodes.Stloc_S || op == OpCodes.Stloc)
                return TryGetOperandLocalIndex(ins.operand, out index);
            return false;
        }

        internal static bool TryGetLocalIndex(CodeInstruction ins, out int index)
        {
            if (IsLocalLoad(ins, out index)) return true;
            if (IsLocalStore(ins, out index)) return true;
            if (ins != null && (ins.opcode == OpCodes.Ldloca_S || ins.opcode == OpCodes.Ldloca))
                return TryGetOperandLocalIndex(ins.operand, out index);
            index = -1;
            return false;
        }

        private static bool TryGetOperandLocalIndex(object operand, out int index)
        {
            LocalVariableInfo lvi = operand as LocalVariableInfo;
            if (lvi != null) { index = lvi.LocalIndex; return index >= 0; }
            if (operand is int) { index = (int)operand; return index >= 0; }
            if (operand is short) { index = (short)operand; return index >= 0; }
            if (operand is byte) { index = (byte)operand; return index >= 0; }
            if (operand is sbyte) { index = (sbyte)operand; return index >= 0; }
            if (operand != null)
            {
                PropertyInfo prop = operand.GetType().GetProperty("Index", BindingFlags.Public | BindingFlags.Instance);
                if (prop != null && prop.PropertyType == typeof(int))
                {
                    index = (int)prop.GetValue(operand, null);
                    return index >= 0;
                }
            }
            index = -1;
            return false;
        }

        internal static bool TryGetArgIndex(CodeInstruction ins, out int index)
        {
            index = -1;
            if (ins == null) return false;
            OpCode op = ins.opcode;
            if (op == OpCodes.Ldarg_0) { index = 0; return true; }
            if (op == OpCodes.Ldarg_1) { index = 1; return true; }
            if (op == OpCodes.Ldarg_2) { index = 2; return true; }
            if (op == OpCodes.Ldarg_3) { index = 3; return true; }
            if (op == OpCodes.Ldarg_S || op == OpCodes.Ldarg ||
                op == OpCodes.Starg_S || op == OpCodes.Starg ||
                op == OpCodes.Ldarga_S || op == OpCodes.Ldarga)
            {
                if (ins.operand is int) { index = (int)ins.operand; return index >= 0; }
                if (ins.operand is short) { index = (short)ins.operand; return index >= 0; }
                if (ins.operand is byte) { index = (byte)ins.operand; return index >= 0; }
                if (ins.operand is sbyte) { index = (sbyte)ins.operand; return index >= 0; }
                if (ins.operand is ParameterInfo) { index = ((ParameterInfo)ins.operand).Position; return index >= 0; }
            }
            return false;
        }

        internal static CodeInstruction CloneLocalLoad(CodeInstruction matchedLoad)
        {
            if (matchedLoad == null) throw new ArgumentNullException("matchedLoad");
            return new CodeInstruction(matchedLoad.opcode, matchedLoad.operand);
        }

        internal static CodeInstruction CreateLocalLoad(IList<CodeInstruction> code, int localIndex)
        {
            if (code != null)
            {
                for (int i = 0; i < code.Count; i++)
                {
                    int idx;
                    if (IsLocalLoad(code[i], out idx) && idx == localIndex && code[i].operand is LocalBuilder)
                        return CloneLocalLoad(code[i]);
                }
                for (int i = 0; i < code.Count; i++)
                {
                    int idx;
                    if (IsLocalStore(code[i], out idx) && idx == localIndex && code[i].operand is LocalBuilder)
                        return new CodeInstruction(OpCodes.Ldloc, code[i].operand);
                }
            }
            if (localIndex == 0) return new CodeInstruction(OpCodes.Ldloc_0);
            if (localIndex == 1) return new CodeInstruction(OpCodes.Ldloc_1);
            if (localIndex == 2) return new CodeInstruction(OpCodes.Ldloc_2);
            if (localIndex == 3) return new CodeInstruction(OpCodes.Ldloc_3);
            return new CodeInstruction(OpCodes.Ldloc, (short)localIndex);
        }

        internal static bool IsFieldLoad(CodeInstruction ins, string declaringType, string fieldName)
        {
            FieldInfo f = ins == null ? null : ins.operand as FieldInfo;
            return ins != null && ins.opcode == OpCodes.Ldfld && f != null &&
                   f.DeclaringType != null && f.DeclaringType.FullName == declaringType && f.Name == fieldName;
        }

        internal static bool IsMethodCall(CodeInstruction ins, string declaringType, string methodName, int paramCount)
        {
            MethodInfo m = ins == null ? null : ins.operand as MethodInfo;
            return ins != null && (ins.opcode == OpCodes.Call || ins.opcode == OpCodes.Callvirt) &&
                   m != null && m.DeclaringType != null && m.DeclaringType.FullName == declaringType &&
                   m.Name == methodName && (paramCount < 0 || m.GetParameters().Length == paramCount);
        }

        private static int CountFieldLoads(MethodInfo method, string declaringType, string fieldName)
        {
            return CountInstructionMatches(method, delegate(OpCode op, object operand)
            {
                FieldInfo f = operand as FieldInfo;
                return op == OpCodes.Ldfld && f != null && f.DeclaringType != null &&
                       f.DeclaringType.FullName == declaringType && f.Name == fieldName;
            });
        }

        private static int CountMethodCalls(MethodInfo method, OpCode callOpcode, string declaringType, string methodName, int paramCount)
        {
            return CountInstructionMatches(method, delegate(OpCode op, object operand)
            {
                MethodInfo m = operand as MethodInfo;
                return op == callOpcode && m != null && m.DeclaringType != null &&
                       m.DeclaringType.FullName == declaringType && m.Name == methodName &&
                       (paramCount < 0 || m.GetParameters().Length == paramCount);
            });
        }

        private static CapabilityStatus ProbeInputIsolation(Assembly asm)
        {
            MethodInfo wmsk = FindMethod(asm, "WorldMapStrategyKit.WMSK", "PerformUserInteraction", new string[0]);
            MethodInfo menu = FindMethod(asm, "MenuSystem", "Update", new string[0]);
            if (FindMethod(asm, "InputManager", "GetButtonDown", new[] { "System.String", "System.Single", "System.Boolean" }) == null ||
                FindMethod(asm, "InputManager", "GetButtonHeld", new[] { "System.String" }) == null ||
                wmsk == null ||
                FindMethod(asm, "ThirdPersonCamera", "Update", new string[0]) == null ||
                FindMethod(asm, "ZoomedCamera", "Update", new string[0]) == null ||
                menu == null)
                return Fail(false, "缺少输入隔离目标方法。");

            if (CountInputCalls(wmsk) < 1 || CountInputCalls(menu) < 1)
                return Fail(false, "输入轮询 IL 特征不匹配。");

            return Ok(false);
        }

        private static CapabilityStatus ProbeCampaignLifecycle(Assembly asm)
        {
            if (FindMethod(asm, "CampaignManager", "LoadCampaign", new[] { "System.String" }) == null ||
                FindMethod(asm, "CampaignManager", "StartCampaign", new[] { "System.String" }) == null ||
                FindMethod(asm, "CampaignManager", "SaveCampaign", new[] { "System.String" }) == null ||
                FindMethod(asm, "CampaignManager", "ExportWorldData", new string[0]) == null ||
                FindMethod(asm, "EngagementData", "SaveCombat", new[] { "System.String" }) == null ||
                FindMethod(asm, "CampaignInterface", "QuitCampaign", new string[0]) == null)
                return Fail(false, "缺少战役生命周期目标方法。");
            if (!HasField(asm, "EngagementData", "isCampaignEngagement"))
                return Fail(false, "缺少 EngagementData.isCampaignEngagement 字段。");
            return Ok(false);
        }

        private static CapabilityStatus ProbeAircraftRegistry(Assembly asm)
        {
            if (FindMethod(asm, "EngagementManager", "BuildUnitDictionaries", new string[0]) == null ||
                FindMethod(asm, "CampaignManager", "LoadCampaign", new[] { "System.String" }) == null ||
                !HasField(asm, "CampaignManager", "campaignData") || !HasField(asm, "CampaignManager", "playerMobile") ||
                !HasField(asm, "CampaignData", "playerMobileObjectSaveData") || !HasField(asm, "MobileMapObject", "type") ||
                !HasField(asm, "MobileMapObject", "unitPrefabs") ||
                !HasField(asm, "EngagementManager", "unitAirDictionary") || !HasField(asm, "EngagementManager", "unitDataDictionary") ||
                !HasField(asm, "AssetLoader", "fullPathLocations") || !HasField(asm, "UnitListData", "payloadDisplayNames") ||
                !HasField(asm, "UnitListData", "payloadIndexes") || !HasField(asm, "UnitListData", "endurance") ||
                !HasField(asm, "UnitListData", "resourceCost")) return Fail(false, "Aircraft registry dependencies are unavailable.");
            return Ok(false);
        }

        private static CapabilityStatus ProbeBaseAircraft(Assembly asm)
        {
            var location = new[] { "MapLocation" };
            var types = FindMethod(asm, "CampaignManager", "GetAirTypesAtLocation", location);
            if (types == null || types.ReturnType != typeof(List<string>) ||
                FindMethod(asm, "CampaignManager", "GetAirNumbersAtLocation", location) == null ||
                FindMethod(asm, "CampaignManager", "GetMapLocationObject", new[] { "System.String" }) == null ||
                FindMethod(asm, "CampaignManager", "SwitchMapLocationFaction", new[] { "MapLocation", "System.Int32" }) == null ||
                FindMethod(asm, "CampaignManager", "CheckLocationTakeover", location) == null ||
                !HasField(asm, "MapLocation", "currentFaction") || !HasField(asm, "MapLocation", "airfieldLevel") ||
                !HasField(asm, "MapLocation", "locationID") || !HasField(asm, "MapLocation", "aircraft0") ||
                !HasField(asm, "MapLocation", "destroyedAir") || !HasField(asm, "MapLocation", "inTheAir") ||
                !HasField(asm, "CampaignData", "aircraft0") || !HasField(asm, "CampaignManager", "playerMobile") ||
                !HasField(asm, "CampaignManager", "landMapLocations") || !HasField(asm, "MobileMapObject", "createdBy") ||
                !HasField(asm, "CampaignInterface", "isSelectingAircraftType") ||
                !HasField(asm, "EngagementManager", "unitAirDictionary") || !HasField(asm, "EngagementManager", "unitDataDictionary"))
                return Fail(false, "Airfield aircraft editor dependencies are unavailable.");
            return Ok(false);
        }

        private static CapabilityStatus ProbeBaseAirSuppression(Assembly asm)
        {
            var targetArgs = new[] { "MapLocation", "MobileMapObject" };
            var support = FindMethod(asm, "CampaignAI", "CheckAirfieldLaunchFighterAirSupport", targetArgs);
            if (support == null || support.ReturnType != typeof(bool) ||
                FindMethod(asm, "CampaignAI", "CheckAirfieldLaunchAirstrikeOnMobile", targetArgs) == null ||
                FindMethod(asm, "CampaignAI", "CheckStrategicBombing", new string[0]) == null ||
                FindMethod(asm, "CampaignManager", "TakeOverMapLocation",
                    new[] { "MapLocation", "System.Boolean", "System.Boolean" }) == null ||
                FindMethod(asm, "CampaignInterface", "SetFireToLocation",
                    new[] { "MapLocation", "System.Boolean" }) == null)
                return Fail(false, "缺少基地起飞干扰所需方法。");
            if (!HasField(asm, "CampaignManager", "landMapLocations") ||
                !HasField(asm, "CampaignInterface", "currentMapObject") ||
                !HasField(asm, "MapLocation", "locationID") ||
                !HasField(asm, "MapLocation", "currentFaction") ||
                !HasField(asm, "MapLocation", "airfieldLevel") ||
                !HasField(asm, "MapLocation", "troops"))
                return Fail(false, "缺少基地起飞干扰所需字段。");
            return Ok(false);
        }

        private static CapabilityStatus ProbeCampaignOverlay(Assembly asm)
        {
            if (FindMethod(asm, "Utilities", "GetMaxSpotTime", new[] { "MobileMapObject" }) == null ||
                FindMethod(asm, "CampaignInterface", "SetContactColor", new[] { "MobileMapObject", "System.Boolean" }) == null ||
                FindMethod(asm, "WorldMapStrategyKit.WMSK", "UpdateFogOfWarLayer", new string[0]) == null)
                return Fail(false, "缺少全图显示挂钩方法。");

            if (!HasField(asm, "CampaignInterface", "factionColours") ||
                !HasField(asm, "CampaignManager", "otherMobile") ||
                !HasField(asm, "CampaignManager", "spottedContacts") ||
                !HasField(asm, "MobileMapObject", "type") ||
                !HasField(asm, "MobileMapObject", "currentFaction") ||
                !HasField(asm, "MobileMapObject", "endurance") ||
                !HasField(asm, "MobileMapObject", "spottedTimer") ||
                !HasProperty(asm, "WorldMapStrategyKit.WMSK", "renderViewport"))
                return Fail(false, "缺少全图显示所需字段。");

            return Ok(false);
        }

        private static CapabilityStatus ProbeManualAimLead(Assembly asm)
        {
            MethodInfo draw = FindMethod(asm, "Map", "DrawWeaponWaypoint", new string[0]);
            if (draw == null ||
                FindMethod(asm, "Utilities", "GetElevationToRange", new[] { "UnityEngine.Vector3", "UnityEngine.Vector3", "System.Single", "System.Single" }) == null ||
                FindMethod(asm, "Utilities", "ConvertKnotToMetrePerSecond", new[] { "System.Single" }) == null)
                return Fail(false, "缺少手动预瞄与航时所需方法。");

            if (!HasField(asm, "Map", "weaponWaypointIsOn") ||
                !HasField(asm, "Map", "weaponLineRender") ||
                !HasField(asm, "Map", "bearingDistanceText") ||
                !HasField(asm, "AmmunitionMoveTorpedo", "runSpeeds") ||
                !HasField(asm, "AmmunitionMoveTorpedo", "runSpeed"))
                return Fail(false, "缺少手动预瞄与航时所需字段。");

            int setPos = CountInstructionMatches(draw, delegate(OpCode op, object operand)
            {
                MethodInfo m = operand as MethodInfo;
                return (op == OpCodes.Call || op == OpCodes.Callvirt) && m != null &&
                       m.DeclaringType != null && m.DeclaringType.FullName == "UnityEngine.LineRenderer" &&
                       m.Name == "SetPosition";
            });
            int setText = CountInstructionMatches(draw, delegate(OpCode op, object operand)
            {
                MethodInfo m = operand as MethodInfo;
                return (op == OpCodes.Call || op == OpCodes.Callvirt) && m != null &&
                       m.DeclaringType != null && m.DeclaringType.FullName == "Map" &&
                       m.Name == "SetBearingDistanceText";
            });
            if (setPos < 2 || setText < 1)
                return Fail(false, "DrawWeaponWaypoint IL 布局不符合预期。");

            return Ok(false);
        }

        private static CapabilityStatus ProbeBasicCampaignTools(Assembly asm)
        {
            if (!HasField(asm, "CampaignData", "commandPoints") ||
                !HasField(asm, "CampaignData", "commandBonusPoints") ||
                !HasField(asm, "CampaignData", "commandPointSpent") ||
                !HasField(asm, "CampaignData", "maxPort") ||
                !HasField(asm, "CampaignData", "maxAirfield") ||
                !HasField(asm, "CampaignInterface", "currentMapObject") ||
                !HasField(asm, "CampaignManager", "landMapLocations") ||
                !HasField(asm, "MapLocation", "currentFaction") ||
                !HasField(asm, "MapLocation", "integrity") ||
                !HasField(asm, "MapLocation", "createShips") ||
                !HasField(asm, "MapLocation", "portLevel") ||
                !HasField(asm, "MapLocation", "airfieldLevel") ||
                !HasField(asm, "MapLocation", "aircraftCooldown") ||
                !HasField(asm, "MapLocation", "troops") ||
                !HasField(asm, "MapLocation", "supplies") ||
                !HasField(asm, "MapLocation", "engineering") ||
                !HasField(asm, "MapLocation", "fuel") ||
                !HasField(asm, "MapLocation", "locationPosition") ||
                !HasField(asm, "MapRadii", "mapRadius") ||
                !HasField(asm, "MapRadii", "mapRadiiMeshRenderers") ||
                !HasField(asm, "Config", "showCampaignLocationRadii"))
                return Fail(false, "缺少基础战役工具所需字段。");

            if (FindMethod(asm, "CampaignInterface", "SetCommandTotal", new string[0]) == null ||
                FindMethod(asm, "CampaignInterface", "SetFireToLocation", new[] { "MapLocation", "System.Boolean" }) == null ||
                FindMethod(asm, "CampaignInterface", "SelectMapObject", new[] { "WorldMapStrategyKit.GameObjectAnimator" }) == null ||
                FindMethod(asm, "CampaignManager", "AllowTakeOverLocation", new[] { "MapLocation" }) == null ||
                FindMethod(asm, "CampaignManager", "TakeOverMapLocation", new[] { "MapLocation", "System.Boolean", "System.Boolean" }) == null ||
                FindMethod(asm, "MapRadii", "CreateMapRadii", new string[0]) == null ||
                FindMethod(asm, "MapRadii", "SetMapRadii", new string[0]) == null)
                return Fail(false, "缺少基础战役工具所需方法。");

            return Ok(false);
        }

        private static CapabilityStatus ProbeBasicCombatTools(Assembly asm)
        {
            if (!HasField(asm, "CombatInterface", "currentUnit") ||
                !HasField(asm, "CombatInterface", "speedChange") ||
                !HasField(asm, "CombatInterface", "turnChange") ||
                !HasField(asm, "TMAData", "currentSolution") ||
                !HasField(asm, "UnitSea", "attackingVesselTMAData") ||
                !HasField(asm, "DamageableSea", "cellsBurning") ||
                !HasField(asm, "DamageableSea", "cellsFlooded") ||
                !HasField(asm, "DamageableSea", "cellsOffline") ||
                !HasField(asm, "DamageableSea", "cellsDamaged") ||
                !HasField(asm, "Weapon", "parentUnit") ||
                !HasField(asm, "Weapon", "totalNumberFired") ||
                !HasField(asm, "Weapon", "interval") ||
                !HasField(asm, "Weapon", "timeBetweenUses") ||
                !HasField(asm, "Weapon", "totalNumberAvailable") ||
                !HasField(asm, "MountData", "timeBetweenFiring") ||
                !HasField(asm, "WeaponMount", "mountData") ||
                !HasField(asm, "WeaponMount", "actionTimers") ||
                !HasField(asm, "WeaponMount", "ammoRemaining") ||
                !HasField(asm, "UnitData", "heelOver") ||
                !HasField(asm, "UnitData", "submergedMaxSpeed") ||
                !HasField(asm, "Unit", "wantedSpeed") ||
                !HasField(asm, "Unit", "wantedTurnRate") ||
                !HasField(asm, "Unit", "usingRadar") ||
                !HasField(asm, "Unit", "usingActiveSonar"))
                return Fail(false, "缺少基础战斗工具所需字段。");

            if (FindMethod(asm, "CombatInterface", "SetUnitNavigationPanel", new string[0]) == null ||
                FindMethod(asm, "RosterInterface", "GetSelectedRosterUnits", new string[0]) == null ||
                FindMethod(asm, "DamageableSea", "UnfloodCompartment", new[] { "System.String" }) == null ||
                FindMethod(asm, "DamageableSea", "RepairCompartment", new[] { "System.String" }) == null ||
                FindMethod(asm, "DamageableSea", "SinkShip", new string[0]) == null ||
                FindMethod(asm, "Utilities", "ConvertMetrePerSecondToKnots", new[] { "System.Single" }) == null)
                return Fail(false, "缺少基础战斗工具所需方法。");

            return Ok(false);
        }

        private static CapabilityStatus Ok(bool highRisk)
        {
            return new CapabilityStatus(true, highRisk, String.Empty);
        }

        private static CapabilityStatus Fail(bool highRisk, string reason)
        {
            return new CapabilityStatus(false, highRisk, reason);
        }

        private static bool HasField(Assembly asm, string typeName, string fieldName)
        {
            Type type = asm.GetType(typeName, false);
            return type != null && type.GetField(fieldName, AnyMember) != null;
        }

        private static bool HasProperty(Assembly asm, string typeName, string propName)
        {
            Type type = asm.GetType(typeName, false);
            return type != null && type.GetProperty(propName, AnyMember) != null;
        }

        private static MethodInfo FindMethod(Assembly asm, string typeName, string methodName, string[] paramTypeNames)
        {
            Type type = asm.GetType(typeName, false);
            if (type == null) return null;
            MethodInfo[] methods = type.GetMethods(AnyMember);
            for (int i = 0; i < methods.Length; i++)
            {
                MethodInfo candidate = methods[i];
                if (!String.Equals(candidate.Name, methodName, StringComparison.Ordinal)) continue;
                ParameterInfo[] parameters = candidate.GetParameters();
                if (parameters.Length != paramTypeNames.Length) continue;
                bool match = true;
                for (int p = 0; p < parameters.Length; p++)
                {
                    if (!MatchesTypeName(parameters[p].ParameterType, paramTypeNames[p]))
                    {
                        match = false;
                        break;
                    }
                }
                if (match) return candidate;
            }
            return null;
        }

        private static bool MatchesTypeName(Type type, string expected)
        {
            if (type == null) return false;
            string full = type.FullName ?? type.Name;
            if (String.Equals(full, expected, StringComparison.Ordinal)) return true;
            if (String.Equals(type.Name, expected, StringComparison.Ordinal)) return true;
            if (type.IsGenericType && expected.Contains("`"))
            {
                string genericName = type.GetGenericTypeDefinition().FullName;
                Type[] args = type.GetGenericArguments();
                string[] argNames = new string[args.Length];
                for (int i = 0; i < args.Length; i++)
                    argNames[i] = args[i].FullName ?? args[i].Name;
                string built = genericName + "<" + String.Join(",", argNames) + ">";
                if (String.Equals(built, expected, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        private static int CountInputCalls(MethodInfo method)
        {
            return CountInstructionMatches(method, delegate(OpCode op, object operand)
            {
                MethodInfo m = operand as MethodInfo;
                if (op != OpCodes.Call || m == null || m.DeclaringType == null) return false;
                if (m.DeclaringType.FullName != "UnityEngine.Input") return false;
                string n = m.Name;
                return n == "GetKey" || n == "GetKeyDown" || n == "GetMouseButton" ||
                       n == "GetMouseButtonDown" || n == "GetMouseButtonUp" || n == "GetAxis";
            });
        }

        private static int CountInstructionMatches(MethodInfo method, Func<OpCode, object, bool> predicate)
        {
            if (method == null || predicate == null) return 0;
            try
            {
                int count = 0;
                foreach (KeyValuePair<OpCode, object> ins in PatchProcessor.ReadMethodBody(method))
                {
                    if (predicate(ins.Key, ins.Value)) count++;
                }
                return count;
            }
            catch
            {
                return 0;
            }
        }

        private static string ComputeAssemblyHash(Assembly assembly)
        {
            try
            {
                string location = assembly == null ? null : assembly.Location;
                if (String.IsNullOrEmpty(location) || !File.Exists(location)) return String.Empty;
                using (var sha = SHA256.Create())
                using (var stream = File.OpenRead(location))
                {
                    byte[] digest = sha.ComputeHash(stream);
                    return BitConverter.ToString(digest).Replace("-", String.Empty);
                }
            }
            catch
            {
                return String.Empty;
            }
        }
    }
}
