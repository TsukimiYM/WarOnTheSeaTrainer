using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;
using WorldMapStrategyKit;
public enum Faction { Player = 0 }
public class MapLocation {public int Stock;}
public class CampaignData {}
public class MobileMapObject:MonoBehaviour {
    public int currentFaction, type;
    public List<string> unitPrefabs = new List<string>{"ship","ship"};
    public List<string> cargo = new List<string>{"0|0|0|0","0|0|0|0"};
    public List<string> cellVariables = new List<string>{"100","100"};
    public List<int> unitInstances = new List<int>{1,2};
}
namespace WorldMapStrategyKit {public class GameObjectAnimator:MonoBehaviour {public MobileMapObject mobileMapObject;}}
public class CampaignManager:MonoBehaviour{
    public static CampaignManager instance;
    public CampaignData campaignData = new CampaignData();
    public List<GameObjectAnimator> playerMobile = new List<GameObjectAnimator>();
    public MapLocation port;
    public int starts,loads;
    public string SetIntListToString(List<int> items){return String.Join("|",items.ConvertAll(x=>x.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToArray());}
    [MethodImpl(MethodImplOptions.NoInlining)] public void StartCampaign(string s){ starts++; }
    [MethodImpl(MethodImplOptions.NoInlining)] public void LoadCampaign(string s){ loads++; }
}
public static class Utilities {
    public static int reloads;
    [MethodImpl(MethodImplOptions.NoInlining)] public static void ReloadMain(){reloads++;}
}
public class CampaignInterface:MonoBehaviour{
    public int quits;
    [MethodImpl(MethodImplOptions.NoInlining)] public void QuitCampaign(){quits++;}
    public static CampaignInterface instance; public GameObjectAnimator currentMapObject; public int selected;
    public int GetShipHighlightedIndex(){return selected;}
}
public class CargoInterface:MonoBehaviour{
    public static CargoInterface instance;
    public int natives, refreshes, shows;
    public int[] caps={100,235,8,0}; public bool failRefresh;
    public float GetPercentDamage(string s){return Int32.Parse(s)/100f;}
    public List<int> GetMaxStockCarried(string prefab,float factor){return new List<int>(Array.ConvertAll(caps, x=>(int)Math.Floor(x*factor)));}
    [MethodImpl(MethodImplOptions.NoInlining)] public void SetCargoInterface(MobileMapObject mmo,int shipIndex,MapLocation ml){shows++; CampaignInterface.instance.selected= shipIndex<0?0:shipIndex;}
    public void CheckCargo(){refreshes++; if(failRefresh)throw new Exception("fixture repaint");var ci=CampaignInterface.instance; SetCargoInterface(ci.currentMapObject.mobileMapObject,ci.selected,CampaignManager.instance.port);}
    [MethodImpl(MethodImplOptions.NoInlining)] public void LoadCargo(int i){natives++; if(CampaignManager.instance.port!=null)CampaignManager.instance.port.Stock--;}
    [MethodImpl(MethodImplOptions.NoInlining)] public void LoadPartialCargo(int i){natives++; if(CampaignManager.instance.port!=null)CampaignManager.instance.port.Stock++;}
}

namespace UnityEngine {
    public class GameObject {public bool Active=true;public bool activeInHierarchy {get{return Active;}}}
    public class MonoBehaviour {public GameObject gameObject=new GameObject();}
    public static class GUILayout {
        public static bool? Choice;
        public static bool Observed;
        public static string LabelText, Warning;
        public static object Style;
        public static bool Toggle(bool current,string text){Observed=current;LabelText=text;return Choice??current;}
        public static void Label(string text,object style){Warning=text;Style=style;}
    }
}
namespace WotsExtendedTrainer {
    internal class TrainerPanel {internal readonly object Muted = new object();}
    internal static class TrainerPlugin {
        internal static int warnings;
        internal static void Report(Exception error){throw new Exception("Unexpected plugin error",error);}
        internal static void ReportWarning(string message){warnings++;}
    }
}
namespace BepInEx.Configuration {
    public class ConfigEntry<T> {public T Value;public ConfigFile ConfigFile;}
    public class ConfigFile {
        public bool SaveOnConfigSet;
        public int saves;
        public void Save(){saves++;}
        public ConfigEntry<T> Bind<T>(string section,string key,T value,string description){
            return new ConfigEntry<T>{ConfigFile=this,Value=value};
        }
    }
}
