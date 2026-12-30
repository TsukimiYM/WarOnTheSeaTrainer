using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Collections;
using System.Collections.Generic;
using System.Text.RegularExpressions;

internal static class VerifyHarmonyBinding {
    static string[] searchDirs;
    static Assembly Resolve(object sender, ResolveEventArgs args) {
        var requested=new AssemblyName(args.Name).Name+".dll";
        foreach(var dir in searchDirs) {
            var p=Path.Combine(dir,requested);
            if(File.Exists(p))return Assembly.LoadFrom(p);
        }
        return null;
    }
    static int Main(string[] args) {
        if(args.Length!=3) return 2;
        var managed=Path.Combine(args[0],@"WarOnTheSea_Data\Managed");
        var core=Path.Combine(args[0],@"BepInEx\core");
        searchDirs=new[]{managed,core,Path.GetDirectoryName(args[1])};
        AppDomain.CurrentDomain.AssemblyResolve+=Resolve;
        try {
            var game=Assembly.LoadFrom(Path.Combine(managed,"Assembly-CSharp.dll"));
            var harmony=Assembly.LoadFrom(Path.Combine(core,"0Harmony.dll"));
            var plugin=Assembly.LoadFrom(args[1]);
            var hooks=plugin.GetType("WotsAirOps.SteamAirHooks",true);
            var get=harmony.GetType("HarmonyLib.AccessTools",true).GetMethod("Method",new[]{typeof(Type),typeof(string),typeof(Type[]),typeof(Type[])});
            var hm=harmony.GetType("HarmonyLib.HarmonyMethod",true);
            var ctor=hm.GetConstructor(new[]{typeof(Type),typeof(string),typeof(Type[])});
            var info=hm.GetField("method",BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance);
            if(get==null||ctor==null||info==null)throw new MissingMemberException("Harmony metadata API");
            var source=File.ReadAllText(args[2]);
            var calls=Regex.Matches(source,@"Hook\s*\(\s*typeof\((?<host>\w+)\)\s*,\s*""(?<name>\w+)""\s*,\s*(?<prefix>null|""\w+"")\s*,\s*(?<postfix>null|""\w+"")(?<args>[^;]*?)\)\s*;");
            int n=0, callbacks=0;
            foreach(Match call in calls){
                var targetType=game.GetType(call.Groups["host"].Value,true);
                var targetName=call.Groups["name"].Value;
                var parameters=Regex.Matches(call.Groups["args"].Value,@"typeof\((\w+)\)").Cast<Match>()
                    .Select(m=>ArgType(game,m.Groups[1].Value)).ToArray();
                var target=(MethodInfo)get.Invoke(null,new object[]{targetType,targetName,parameters,null});
                if(target==null)throw new MissingMethodException(targetType.Name,targetName);
                ++n;
                foreach(var slot in new[]{"prefix","postfix"}){
                    var callback=call.Groups[slot].Value.Trim('"');
                    if(callback=="null")continue;
                    var actual=ctor.Invoke(new object[]{hooks,callback,null});
                    var bound=(MethodInfo)info.GetValue(actual);
                    if(bound==null||bound.DeclaringType!=hooks||bound.Name!=callback||!bound.IsStatic)
                        throw new MissingMethodException(hooks.Name,callback);
                    ++callbacks;
                }
            }
            var auto=plugin.GetType("WotsAirOps.SteamAutoResume",true);
            int autoCount=0;
            foreach(var name in new[]{"LaunchAutoScouts","LaunchAutoScout"}){
                var target=(MethodInfo)get.Invoke(null,new object[]{game.GetType("AutoPlayerManager",true),name,
                    name=="LaunchAutoScouts"?Type.EmptyTypes:new[]{typeof(string)},null});
                if(target==null)throw new MissingMethodException(name);
                ++n;
                string callback=autoCount++==0?"DeferAll":"DeferOne";
                var patch=ctor.Invoke(new object[]{auto,callback,null});
                var bound=(MethodInfo)info.GetValue(patch);
                if(bound==null||bound.DeclaringType!=auto||bound.Name!=callback||!bound.IsStatic||
                   bound.ReturnType!=typeof(bool)||!bound.GetParameters().Select(p=>p.ParameterType).SequenceEqual(target.GetParameters().Select(p=>p.ParameterType)))
                    throw new InvalidOperationException("AutoResume binding mismatch: "+callback);
                ++callbacks;
            }
            if(n<17||callbacks<n)throw new InvalidOperationException("Incomplete hook list.");
            Console.WriteLine("Actual Harmony AccessTools lookup: {0}/{0}; HarmonyMethod constructors: {1}/{1}; .NET Framework isolated child only. No patches applied or Unity methods invoked.",n,callbacks);
            VerifyPortTranspiler(game,harmony,plugin);
            VerifyTiming(plugin);
            return 0;
        }catch(Exception ex){Console.Error.WriteLine(ex); return 1;}
    }
    static void VerifyTiming(Assembly plugin) {
        var timer=plugin.GetType("WotsAirOps.SteamAirTimings",true).GetMethod("Seconds",BindingFlags.Public|BindingFlags.Static);
        var op=plugin.GetType("WotsAirOps.CampaignOperation",true);
        int tests=0;
        foreach(bool loaded in new[]{false,true}) {
            foreach(int n in new[]{1,4}) {
                foreach(bool fast in new[]{false,true}) {
                    string[] names={"Preparation","Takeoff","Supply","Landing"};
                    float[] expected={loaded?160:0,20*n,210,30*n};
                    for(int i=0;i<names.Length;i++){
                        float result=(float)timer.Invoke(null,new object[]{Enum.Parse(op,names[i]),n,fast,loaded});
                        if(result!=(fast?0:expected[i])) throw new InvalidOperationException("Candidate timing: "+names[i]+" loaded="+loaded+" count="+n+" fast="+fast+" got="+result);
                        tests++;
                    }
                }
            }
        }
        Console.WriteLine("Real compiled SteamAirTimings.Seconds: {0}/{0} timing cases.",tests);
    }
    static void VerifyPortTranspiler(Assembly game,Assembly harmony,Assembly plugin) {
        var code=harmony.GetType("HarmonyLib.CodeInstruction",true);
        var processor=harmony.GetType("HarmonyLib.PatchProcessor",true);
        var get=processor.GetMethod("GetOriginalInstructions",new[]{typeof(MethodBase),typeof(ILGenerator)});
        var tools=plugin.GetType("WotsExtendedTrainer.CarrierTools",true);
        const BindingFlags flags=BindingFlags.NonPublic|BindingFlags.Static;
        var prepare=tools.GetMethod("Prepare",flags);
        var transpile=tools.GetMethod("Transpile",flags);
        var arg=tools.GetMethod("Arg",flags);
        var local=tools.GetMethod("Local",flags);
        var fleet=Enum.Parse(tools.GetNestedType("SourceKind",BindingFlags.NonPublic),"Fleet");
        var resupply=game.GetType("ResupplyShips",true);
        var map=game.GetType("MobileMapObject",true);
        var getter=tools.GetMethod("ReadPortCapacity",flags);
        var opcode=code.GetField("opcode");
        var operand=code.GetField("operand");
        var unitData=game.GetType("UnitData",true);
        var cap=unitData.GetField("aircraftTotal");
        var type=unitData.GetField("aircraftOnBoard");
        int total=0,cases=0;
        foreach(var row in new[]{
           new {Name="ResetAircraft",Signature=new[]{map},Types=0,Caps=1,A=1,L=0,Local=true},
           new {Name="GetShipAircraftCost",Signature=new[]{typeof(int),map},Types=1,Caps=1,A=2,L=1,Local=false},
           new {Name="NumberOfMissingAircraftOnShip",Signature=new[]{map,typeof(int)},Types=0,Caps=2,A=1,L=2,Local=false}
        }){
            var target=resupply.GetMethod(row.Name,BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Static,null,row.Signature,null);
            if(target==null)throw new MissingMethodException(row.Name);
            var loads=Array.CreateInstance(code,2);
            loads.SetValue(arg.Invoke(null,new object[]{row.A}),0);
            loads.SetValue((row.Local?local:arg).Invoke(null,new object[]{row.L}),1);
            prepare.Invoke(null,new object[]{resupply,row.Name,row.Signature,fleet,row.Types,row.Caps,loads});
            var input=get.Invoke(null,new object[]{target,null});
            var output=((IEnumerable)transpile.Invoke(null,new[]{input,target})).Cast<object>().ToList();
            int n=0,nativeReads=0,types=0;
            foreach(var instr in output){
                var op=(OpCode)opcode.GetValue(instr);
                var oper=operand.GetValue(instr);
                if(op==OpCodes.Call&&Equals(oper,getter))n++;
                if(op==OpCodes.Ldfld&&(Equals(oper,cap)||Equals(oper,type)))nativeReads++;
                if(op==OpCodes.Call&&oper is MethodInfo&&((MethodInfo)oper).DeclaringType==tools&&((MethodInfo)oper).Name=="ReadTypes")types++;
            }
            if(n!=row.Caps||nativeReads!=0||types!=row.Types)
                throw new InvalidOperationException(row.Name+" actual transpiler injection expected "+row.Caps+" capacity calls, got "+n+", residual native reads "+nativeReads+", type getter calls "+types);
            total+=n;cases++;
        }
        Console.WriteLine("Actual CarrierTools.Prepare/Transpile replay on real Steam IL: {0}/{0} resupply methods; {1}/{1} capacity reads redirected; originals never executed.",cases,total);
        var targets=plugin.GetType("WotsAirOps.SteamAirTimings",true).GetMethod("PortTargets",BindingFlags.Static|BindingFlags.Public);
        int tests=0;
        CheckPort(targets,new[]{4,4},new[]{3,3},new[]{1,1},0,new[]{4,4},ref tests);
        CheckPort(targets,new[]{4,4},new[]{1,1},new[]{1,1},3,new[]{3,2},ref tests);
        CheckPort(targets,new[]{4,4},new[]{5,0},new[]{1,0},0,new[]{6,2},ref tests);
        CheckPort(targets,new[]{4,4},new[]{5,1},new[]{1,0},2,new[]{6,1},ref tests);
        CheckPort(targets,new[]{4,4},new[]{0,0},new[]{4,0},4,new[]{4,0},ref tests);
        Console.WriteLine("Real compiled PortTargets pure function: {0}/{0} reservation/foreign/over-capacity cases.",tests);
    }
    static void CheckPort(MethodInfo m,int[] caps,int[] ready,int[] busy,int other,int[] expected,ref int count) {
        var actual=(IEnumerable<int>)m.Invoke(null,new object[]{caps,ready,busy,other});
        if(!actual.SequenceEqual(expected))throw new InvalidOperationException("PortTargets ["+String.Join(",",actual)+"] expected ["+String.Join(",",expected)+"]");
        count++;
    }
    static Type ArgType(Assembly game,string n){
        switch(n){
            case "string": return typeof(string);
            case "int": return typeof(int);
            case "bool": return typeof(bool);
            case "Vector2": return game.GetType("CampaignInterface",true).GetMethod("MoveMobileToDestination",BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance).GetParameters()[1].ParameterType;
            case "GameObjectAnimator": return game.GetType("WorldMapStrategyKit.GameObjectAnimator",true);
            default:return game.GetType(n,true);
        }
    }
}

