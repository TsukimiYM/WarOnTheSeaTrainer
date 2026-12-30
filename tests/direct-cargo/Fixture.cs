using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using UnityEngine;
using WorldMapStrategyKit;
using WotsExtendedTrainer;

namespace Fixture {
    public static class Runner {
        static int checks;
        static readonly TrainerPanel tools = new TrainerPanel();
        static void Ok(bool condition,string name){checks++;if(!condition)throw new Exception(name);}
        static void Draw(bool? choice){
            GUILayout.Choice=choice;
            DirectCargo.DrawToggle(tools);
            GUILayout.Choice=null;
        }

        public static void Main(string[] args){
            // Use the installed HarmonyX in an isolated process. Only the synthetic game is patched.
            AppDomain.CurrentDomain.AssemblyResolve += (sender, request) => {
                string path=Path.Combine(args[0],new AssemblyName(request.Name).Name+".dll");
                return File.Exists(path)?Assembly.LoadFrom(path):null;
            };
            Run();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void Run(){
            var config=new BepInEx.Configuration.ConfigFile();
            TrainerLocale.BindConfig(config);
            DirectCargo.Install("TrainerDev.directCargo");
            Ok(DirectCargo.Ready,"installed");
            var cm=CampaignManager.instance=new CampaignManager();var ci=CampaignInterface.instance=new CampaignInterface();var panel=CargoInterface.instance=new CargoInterface();
            var m=new MobileMapObject();var sprite=new GameObjectAnimator{mobileMapObject=m};ci.currentMapObject=sprite;cm.playerMobile.Add(sprite);panel.CheckCargo();
            Draw(null);Ok(!GUILayout.Observed,"initial off");Ok(GUILayout.Warning=="装卸完成后请关闭，以免误操作","visible Chinese warning");Ok(GUILayout.Style==tools.Muted,"muted hint");
            TrainerLocale.SetLanguage("ru");Draw(null);Ok(GUILayout.LabelText=="Прямая правка груза (без порта и запасов)","compact Russian label");TrainerLocale.SetLanguage("zh-CN");
            int saves=config.saves;
            panel.LoadCargo(0);Ok(panel.natives==1,"default native");Draw(true);
            for(int ship=0;ship<2;ship++){ci.selected=ship;panel.CheckCargo();int other=1-ship;var sentinel=m.cargo[other];
                for(int row=0;row<3;row++){string expected=row==0?"100|0|0|0":row==1?"0|235|0|0":"0|0|8|0";
                    panel.LoadCargo(row);Ok(m.cargo[ship]==expected,"at sea load");Ok(m.cargo[other]==sentinel,"other ship untouched");
                    panel.LoadCargo((row+1)%4);Ok(m.cargo[ship]==expected,"cannot mix");
                    panel.LoadPartialCargo(row);string part=row==0?"90|0|0|0":row==1?"0|212|0|0":expected;Ok(m.cargo[ship]==part,"native partial");
                    panel.LoadCargo(row);Ok(m.cargo[ship]=="0|0|0|0","at sea delete");}
            }
            ci.selected=0;panel.CheckCargo();
            panel.caps[3]=40;panel.LoadCargo(3);Ok(m.cargo[0]=="0|0|0|40","fuel load");panel.LoadPartialCargo(3);Ok(m.cargo[0]=="0|0|0|36","fuel partial unload");panel.LoadCargo(3);Ok(m.cargo[0]=="0|0|0|0","fuel unload");panel.caps[3]=0;
            foreach(int stock in new[]{0,1,1000}){cm.port=new MapLocation{Stock=stock};panel.LoadCargo(0);Ok(m.cargo[0]=="100|0|0|0","port fill");Ok(cm.port.Stock==stock,"port untouched load");
                panel.LoadCargo(0);Ok(m.cargo[0]=="0|0|0|0" && cm.port.Stock==stock,"port untouched delete");}
            m.cellVariables[0]="50";panel.LoadCargo(0);Ok(m.cargo[0]=="50|0|0|0","damage adjusted capacity");panel.LoadCargo(0);m.cellVariables[0]="100";
            foreach(string bad in new[]{"","0|0|0","0|0|0|0|0","-1|0|0|0","junk|0|0|0","2147483648|0|0|0","0|0|-1|0","1|2|0|0"}){m.cargo[0]=bad;panel.LoadCargo(0);Ok(m.cargo[0]==bad,"invalid "+bad);}m.cargo[0]="0|0|0|0";
            foreach(int row in new[]{-1,4,3}){panel.LoadCargo(row);Ok(m.cargo[0]=="0|0|0|0","bad row or zero capacity");}
            panel.LoadPartialCargo(0);Ok(m.cargo[0]=="0|0|0|0","empty partial");
            ci.selected=1;panel.LoadCargo(1);Ok(m.cargo[1]=="0|0|0|0","stale index");ci.selected=0;
            m.unitInstances[0]++;panel.LoadCargo(1);Ok(m.cargo[0]=="0|0|0|0","stale slot");panel.CheckCargo();
            m.currentFaction=1;panel.LoadCargo(0);Ok(m.cargo[0]=="0|0|0|0","enemy");m.currentFaction=0;
            m.type=2;panel.LoadCargo(0);Ok(m.cargo[0]=="0|0|0|0","air");m.type=0;
            cm.playerMobile.Clear();panel.LoadCargo(0);Ok(m.cargo[0]=="0|0|0|0","nonplayer selection"); cm.playerMobile.Add(sprite);
            ci.currentMapObject=null;panel.LoadCargo(0);Ok(m.cargo[0]=="0|0|0|0","null selection");ci.currentMapObject=sprite;
            panel.gameObject.Active=false;panel.LoadCargo(0);Ok(m.cargo[0]=="0|0|0|0","hidden panel");panel.gameObject.Active=true;
            var second=new CargoInterface();second.LoadCargo(0);Ok(m.cargo[0]=="0|0|0|0" && second.natives==0,"stale panel");
            m.cargo[0]="120|0|0|0";panel.LoadPartialCargo(0);Ok(m.cargo[0]=="110|0|0|0","overcap partial not double-loss");panel.LoadCargo(0);
            panel.failRefresh=true;panel.LoadCargo(0);Ok(m.cargo[0]=="100|0|0|0" && panel.natives==1,"refresh exception no replay");panel.failRefresh=false;
            Draw(false);panel.LoadCargo(0);Ok(panel.natives==2 && cm.port.Stock==999,"off restores original");Draw(true);
            Ok(TrainerPlugin.warnings==1,"refresh warning");
            Ok(config.saves==saves,"toggle does not save configuration");
            cm.LoadCampaign("fixture");Draw(null);Ok(!GUILayout.Observed && cm.loads==1,"same-object load resets");panel.LoadCargo(0);Ok(panel.natives==3,"native after load");
            Draw(true);cm.StartCampaign("");Draw(null);Ok(!GUILayout.Observed && cm.starts==1,"new campaign resets");Draw(true);
            var oldData=cm.campaignData;cm.campaignData=new CampaignData();Draw(null);Ok(!GUILayout.Observed,"other campaign off");cm.campaignData=oldData;
            cm.StartCampaign("fixture");Draw(null);Ok(!GUILayout.Observed,"restart and load via shared start");TrainerLocale.SetLanguage("en");Draw(null);Ok(GUILayout.Warning.Contains("Turn off"),"english warning");
            foreach(Action reset in new Action[]{()=>cm.StartCampaign(""),()=>cm.LoadCampaign("fixture"),ci.QuitCampaign,Utilities.ReloadMain}){
                panel.CheckCargo();Draw(true);reset();Draw(null);
                Ok(!GUILayout.Observed,"reset clears direct mode");
                Draw(true);
                int refreshes=panel.refreshes;
                string before=m.cargo[0];
                panel.LoadCargo(0);
                Ok(m.cargo[0]==before && panel.refreshes==refreshes && panel.natives==3,"reset discards panel snapshot");
            }
            Ok(ci.quits==1 && Utilities.reloads==1,"native exit methods still run");
            DirectCargo.Uninstall();
            panel.LoadCargo(0);
            Ok(!DirectCargo.Ready && panel.natives==4,"unpatch clean");
            Console.WriteLine("PASS "+checks+" DirectCargo checks with HarmonyX, production rules and locales, synthetic host/UI.");
        }
    }
}
