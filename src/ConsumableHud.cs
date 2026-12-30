// Copyright (C) 2026 TsukimiYM | GPL-3.0-only with Host Application Linking Exception (see LICENSE and LICENSE-EXCEPTION.md)
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace WotsTrainer109A
{
    // Only the five interactive Image objects are raycast targets. No screen-sized raycast blocker.
    internal sealed class ConsumableHit : MonoBehaviour, IPointerDownHandler, IPointerUpHandler
    {
        internal int Action;
        public void OnPointerDown(PointerEventData e) { if (e.button == PointerEventData.InputButton.Left) ConsumableHud.Down(Action); }
        public void OnPointerUp(PointerEventData e) { if (e.button == PointerEventData.InputButton.Left) ConsumableHud.Up(Action); }
    }

    internal static class ConsumableHud
    {
        private sealed class Part
        {
            internal RectTransform Root; internal Text Caption, Count, Timer;
            internal Image Image, Mask, Icon; internal Rect Box;
        }
        private static GameObject root;
        private static RectTransform surface;
        private static Part handle, gear, panel, dc, repair, settingsPanel, sizeSwitch;
        private const int ChoiceFirst=NationalDeck.Last+1,ChoiceLast=ChoiceFirst+3+(NationalDeck.Last-NationalDeck.First+1);
        private static Part settingsTitle, settingsFooter, timingMode;
        private static readonly Part[] adjustments=new Part[12],timeValues=new Part[2];
        private static readonly int[] increments={-60,-10,-1,1,10,60};
        private const int Mode=ChoiceLast+1,AdjustFirst=Mode+1;
        private static bool timingOpen;
        private static int editing;
        private static Unit editingShip;
        private static readonly Part[] choices=new Part[ChoiceLast-ChoiceFirst+1];
        private static string choiceFeedback="";
        private static float choiceUntil;
        private static Unit choiceShip;
        private static readonly Part[] national=new Part[NationalDeck.Last-NationalDeck.First+1];
        private static Unit noteShip;
        private static Part tip;
        private static int noteAction=-1;
        private static Font font;
        private static readonly Color Normal=new Color(.16f,.31f,.38f,.96f), Bright=new Color(.22f,.60f,.54f,.97f),
            Dark=new Color(.095f,.15f,.19f,.96f), Back=new Color(.055f,.105f,.13f,.88f),
            IconReady=new Color(1f,1f,1f,.98f), IconMuted=new Color(.72f,.84f,.88f,.45f),
            IconActive=new Color(1f,1f,1f,.56f), IconCooldown=new Color(.70f,.82f,.86f,.36f),
            IconSpent=new Color(.60f,.72f,.76f,.22f), ShadowTint=new Color(.03f,.06f,.08f,.85f);
        private static readonly Dictionary<string,Sprite> iconSprites=new Dictionary<string,Sprite>(8);
        private static readonly List<Texture2D> iconTextures=new List<Texture2D>(8);
        private static readonly string[] NationalIconNames={
            "aux_aa","aux_secondary","sea_search","engine_boost","smoke","torpedo_boost","surveillance_radar","main_reload","emergency_engine"
        };
        private static bool open, settings, dragging;
        private static int pressed=-1, released=-1, scaleIndex=1;
        private static float downAt, noteUntil, scale=1;
        private static string note="";
        private static Unit pressedShip;
        private static Vector2 downPoint, startPosition, position=new Vector2(38,150);
        private static Vector2 Mouse { get { var p=Input.mousePosition; return new Vector2(p.x, Screen.height-p.y); } }
        private static string L(string key){return TrainerLocale.T("cons."+key);}
        internal static void Reset()
        {
            Hide(); timingOpen=false;editing=0;editingShip=null;open=false; settings=false; note=""; noteUntil=0; noteAction=-1; released=-1; choiceFeedback=""; choiceShip=null;
            if (root != null) UnityEngine.Object.Destroy(root);
            root=null; surface=null;
        }
        internal static void DisposeIcons()
        {
            foreach (var kv in iconSprites) if (kv.Value != null) UnityEngine.Object.Destroy(kv.Value);
            iconSprites.Clear();
            for (int i = 0; i < iconTextures.Count; i++) if (iconTextures[i] != null) UnityEngine.Object.Destroy(iconTextures[i]);
            iconTextures.Clear();
        }
        private static Sprite LoadIcon(string key)
        {
            Sprite cached;
            if (iconSprites.TryGetValue(key, out cached)) return cached;
            try
            {
                string res = "WotsTrainer109A.assets.icons.consumables." + key + ".png";
                using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(res))
                {
                    if (stream == null) { iconSprites[key] = null; return null; }
                    byte[] bytes = new byte[stream.Length];
                    int offset = 0;
                    while (offset < bytes.Length)
                    {
                        int n = stream.Read(bytes, offset, bytes.Length - offset);
                        if (n <= 0) break;
                        offset += n;
                    }
                    var tex = new Texture2D(2, 2, TextureFormat.ARGB32, false);
                    tex.filterMode = FilterMode.Bilinear;
                    tex.wrapMode = TextureWrapMode.Clamp;
                    if (!tex.LoadImage(bytes, true))
                    {
                        UnityEngine.Object.Destroy(tex);
                        iconSprites[key] = null;
                        return null;
                    }
                    var sp = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(.5f, .5f), 100f);
                    iconTextures.Add(tex);
                    iconSprites[key] = sp;
                    return sp;
                }
            }
            catch (Exception ex)
            {
                TrainerPlugin.Report(ex);
                iconSprites[key] = null;
                return null;
            }
        }
        private static void AttachIcon(Part p, string key, string[] fallback)
        {
            var sp = LoadIcon(key);
            if (sp != null && p.Icon != null)
            {
                p.Icon.sprite = sp;
                p.Icon.color = IconReady;
                p.Icon.gameObject.SetActive(true);
                return;
            }
            if (p.Icon != null) p.Icon.gameObject.SetActive(false);
            Mark(p, fallback, 23, 5, 2);
        }
        internal static void Hide()
        {
            if (root!=null && root.activeSelf) root.SetActive(false);
            Cancel(); noteAction=-1;noteShip=null;
        }
        internal static void Cancel() { pressed=-1; dragging=false; pressedShip=null; }
        private static Part Make(string name, int action, bool skill=false)
        {
            var obj=new GameObject(name,typeof(RectTransform),typeof(CanvasRenderer),typeof(Image));
            var rt=(RectTransform)obj.transform; rt.SetParent(surface,false);
            var image=obj.GetComponent<Image>(); image.color=Back; image.raycastTarget=action>=0;
            if(action>=0) obj.AddComponent<ConsumableHit>().Action=action;
            var p=new Part{ Root=rt, Image=image };
            if(skill)
            {
                var sh=new GameObject("Remaining fraction",typeof(RectTransform),typeof(CanvasRenderer),typeof(Image));
                sh.transform.SetParent(rt,false); p.Mask=sh.GetComponent<Image>(); p.Mask.raycastTarget=false;
                p.Mask.rectTransform.anchorMin=Vector2.zero; p.Mask.rectTransform.anchorMax=Vector2.one;
                p.Mask.rectTransform.offsetMin=Vector2.zero; p.Mask.rectTransform.offsetMax=Vector2.zero;
                var ic=new GameObject("Icon",typeof(RectTransform),typeof(CanvasRenderer),typeof(Image));
                ic.transform.SetParent(rt,false); p.Icon=ic.GetComponent<Image>(); p.Icon.raycastTarget=false;
                p.Icon.preserveAspect=true;
                p.Icon.rectTransform.anchorMin=Vector2.zero; p.Icon.rectTransform.anchorMax=Vector2.one;
                p.Icon.rectTransform.offsetMin=new Vector2(5,5); p.Icon.rectTransform.offsetMax=new Vector2(-5,-5);
                ic.SetActive(false);
                p.Count=Label(rt,11,TextAnchor.LowerRight,true); p.Timer=Label(rt,15,TextAnchor.MiddleCenter,true);
            }
            p.Caption=Label(rt,skill ? 12 : 17,skill ? TextAnchor.UpperCenter : TextAnchor.MiddleCenter);
            return p;
        }
        private static Text Label(RectTransform parent,int pts,TextAnchor align,bool shadow=false)
        {
            var o=new GameObject("Caption",typeof(RectTransform),typeof(CanvasRenderer),typeof(Text));
            var t=o.GetComponent<Text>(); var r=t.rectTransform; r.SetParent(parent,false);
            r.anchorMin=Vector2.zero; r.anchorMax=Vector2.one; r.offsetMin=new Vector2(3,2); r.offsetMax=new Vector2(-3,-2);
            t.font=font; t.fontSize=pts; t.resizeTextForBestFit=true; t.resizeTextMinSize=8; t.resizeTextMaxSize=pts; t.color=Color.white; t.alignment=align; t.raycastTarget=false;
            t.horizontalOverflow=HorizontalWrapMode.Wrap; t.verticalOverflow=VerticalWrapMode.Truncate;
            if(shadow)
            {
                var sh=o.AddComponent<Shadow>();
                sh.effectColor=ShadowTint;
                sh.effectDistance=new Vector2(1f,-1f);
            }
            return t;
        }
        // Original line-art emblems. No game texture or external asset is required.
        private static void Mark(Part p, string[] rows, float x, float y, float pixel)
        {
            for(int row=0;row<rows.Length;row++)
            {
                string bits=rows[row];
                for(int left=0;left<bits.Length;)
                {
                    if(bits[left]!='#'){left++;continue;}
                    int right=left+1;while(right<bits.Length&&bits[right]=='#')right++;
                    var o=new GameObject("Emblem",typeof(RectTransform),typeof(CanvasRenderer),typeof(Image));
                    var im=o.GetComponent<Image>(); im.raycastTarget=false; im.color=new Color(.83f,.93f,.96f,.84f);
                    var r=im.rectTransform;r.SetParent(p.Root,false);r.anchorMin=r.anchorMax=r.pivot=new Vector2(0,1);
                    r.anchoredPosition=new Vector2(x+left*pixel,-y-row*pixel);r.sizeDelta=new Vector2((right-left)*pixel,pixel);
                    left=right;
                }
            }
        }
        private static void Build()
        {
            root=new GameObject("Trainer: battle consumables",typeof(RectTransform),typeof(Canvas),typeof(GraphicRaycaster));
            UnityEngine.Object.DontDestroyOnLoad(root);
            var cv=root.GetComponent<Canvas>(); cv.renderMode=RenderMode.ScreenSpaceOverlay; cv.sortingOrder=32000;
            var o=new GameObject("HUD",typeof(RectTransform)); surface=(RectTransform)o.transform; surface.SetParent(root.transform,false);
            surface.anchorMin=surface.anchorMax=surface.pivot=new Vector2(0,1);
            font=Resources.GetBuiltinResource<Font>("Arial.ttf");
            panel=Make("Panel (pass through)",-1); settingsPanel=Make("Settings (pass through)",-1);
            settingsTitle=Make("Settings title (pass through)",-1);
            settingsFooter=Make("Settings status (pass through)",-1);
            settingsTitle.Caption.resizeTextMaxSize=15;
            settingsFooter.Caption.resizeTextMaxSize=12;
            for(int a=ChoiceFirst;a<=ChoiceLast;a++)
            {
                var p=Make("Loadout option "+a,a);
                p.Caption.resizeTextMaxSize=12;
                choices[a-ChoiceFirst]=p;
            }
            timingMode=Make("Timing mode",Mode);
            for(int i=0;i<2;i++)timeValues[i]=Make("Timing value "+i,-1);
            for(int i=0;i<adjustments.Length;i++){
                var p=Make("Adjust seconds "+i,(AdjustFirst+i));
                int step=increments[i%6];
                p.Caption.text=(step>0?"+":"")+step.ToString();adjustments[i]=p;
            }
            handle=Make("Tap or hold",0); gear=Make("Settings",1); dc=Make("Damage control",2,true); repair=Make("Repair",3,true);
            string[][] badges={
                new[]{".#....#.","..#..#..","...##...","##.##.##","...##...","..#..#.."},
                new[]{"#.#..#.#",".######.","..####..","...##...","...##..."},new[]{"...##...","..#..#..",".#....#.","...##...","..#..#..",".#....#."},
                new[]{"##...##.",".##...##","..##...#",".##...##","##...##."},new[]{"..##....",".##..##.",".....##.","..###...","##...##.",".######."},
                new[]{"..#.....","...##...",".#####..","######.#","...###..","....#..."},
                new[]{"...##...","..#..#..",".#....#.","#######."},new[]{"...#....",".#####..","...#....","..####.."},
                new[]{"##..##..",".##..##.","..##..##",".##..##.","##..##.."}};
            for(int id=NationalDeck.First;id<=NationalDeck.Last;id++)
            {
                int idx=id-NationalDeck.First;
                var p=Make("National skill "+id,id,true);national[idx]=p;
                AttachIcon(p,NationalIconNames[idx],badges[idx]);
            }
            sizeSwitch=Make("Change size",4); tip=Make("Skill tooltip (pass through)",-1); tip.Image.color=Back; tip.Caption.resizeTextMaxSize=14;
            Mark(gear,new[]{"...##...","##.##.##",".######.",".##..##.","###..###",".######.","##.##.##","...##..."},7,7,2);
            AttachIcon(dc,"dc",new[]{"#......#",".######.","...##...","...##...",".######.","#......#",".##..##."});
            AttachIcon(repair,"repair",new[]{"...##...","...##...",".######.",".######.","...##...","...##..."});
        }
        private static void Box(Part p,float x,float y,float w,float h,bool visible)
        {
            var r=p.Root; if(r.gameObject.activeSelf!=visible) r.gameObject.SetActive(visible);
            if(!visible) return;
            var rect=new Rect(x,y,w,h);
            if(p.Box==rect) return; p.Box=rect;
            r.anchorMin=r.anchorMax=r.pivot=new Vector2(0,1); r.anchoredPosition=new Vector2(x,-y); r.sizeDelta=new Vector2(w,h);
        }
        private static void Layout(HullLedger book)
        {
            int added=0;var deck=book==null?null:book.National;
            bool showDC=book==null||book.DCChoice!=0,showRepair=book==null||book.RepairChoice!=0;
            for(int id=NationalDeck.First;id<=NationalDeck.Last;id++)if(deck!=null&&deck.Slot(id)!=null)added++;
            float panelWidth=Mathf.Max(4,4+70*(added+(showDC?1:0)+(showRepair?1:0)));
            bool config=open&&settings;
            // Scale the whole overlay to fit (including the full text-only settings list).
            float requiredWidth=34+Mathf.Max(panelWidth,config?480:0),requiredHeight=config?578:70;
            float wanted=(scaleIndex==0 ? .85f : scaleIndex==2 ? 1.2f : 1f)*Mathf.Clamp(Screen.height/900f,.8f,1.5f);
            scale=Mathf.Max(.1f,Mathf.Min(wanted,Mathf.Min(Screen.width/requiredWidth,Screen.height/requiredHeight)));
            position.x=Mathf.Clamp(position.x,0,Mathf.Max(0,Screen.width-(open?requiredWidth:30)*scale));
            position.y=Mathf.Clamp(position.y,0,Mathf.Max(0,Screen.height-(open?requiredHeight:30)*scale));
            surface.anchoredPosition=new Vector2(position.x,-position.y); surface.localScale=new Vector3(scale,scale,1);
            Box(panel,34,0,panelWidth,70,open&&panelWidth>4); Box(settingsPanel,34,74,480,504,config);
            Box(settingsTitle,40,78,195,32,config);
            Box(timingMode,239,78,135,32,config);
            for(int r=0;r<2;r++){
                bool edit=config&&timingOpen&&book!=null;
                Box(timeValues[r],40,471+35*r,158,31,edit);
                for(int j=0;j<6;j++)Box(adjustments[r*6+j],202+51*j,471+35*r,48,31,edit);
            }
            Box(sizeSwitch,378,78,130,32,config);
            Box(settingsFooter,40,544,468,30,config);
            Box(handle,0,0,30,30,true); Box(gear,0,34,30,30,open);
            int column=0;
            Box(dc,40+70*column,4,62,62,open&&showDC);if(showDC)column++;
            Box(repair,40+70*column,4,62,62,open&&showRepair);if(showRepair)column++;
            for(int id=NationalDeck.First;id<=NationalDeck.Last;id++)
            {
                bool show=open&&deck!=null&&deck.Slot(id)!=null;
                Box(national[id-NationalDeck.First],40+70*column,4,62,62,show);
                if(show)column++;
            }
            for(int a=ChoiceFirst;a<=ChoiceLast;a++)
            {
                int n=a-ChoiceFirst;
                // Two columns: ordinary/emergency engine are neighbors, like DC and repair.
                int cell=n;
                if(n>=4)
                {
                    int id=n-4+NationalDeck.First;
                    switch(id){
                        case NationalDeck.Search:cell=6;break; case NationalDeck.Radar:cell=7;break;
                        case NationalDeck.Engine:cell=8;break; case NationalDeck.Emergency:cell=9;break;
                        case NationalDeck.Smoke:cell=10;break; case NationalDeck.Reload:cell=11;break;
                        case NationalDeck.MainReload:cell=12;break;
                    }
                }
                Box(choices[n],40+(cell%2)*236,114+(cell/2)*44,232,40,config);
            }
            if(!open) Box(tip,0,0,0,0,false);
        }
        private static bool ChoiceAction(int a){return a>=ChoiceFirst&&a<=ChoiceLast;}
        private static string SkillLabel(int id)
        {
            return id==NationalDeck.AA?"auxAA":id==NationalDeck.Secondary?"auxSecondary":NationalDeck.Label(id);
        }
        private static string ChoiceLabel(int a)
        {
            int n=a-ChoiceFirst;
            return n<4? (n==0?"dc":n==1?"soviet":n==2?"repair":"british") : SkillLabel(n-4+NationalDeck.First);
        }
        private static void PaintChoices(HullLedger book, Unit ship)
        {
            var deck=book==null?null:book.National;float now=BattleConsumables.Now;
            for(int a=ChoiceFirst;a<=ChoiceLast;a++)
            {
                int n=a-ChoiceFirst;bool family=n<4,repair=n>=2&&n<4;int variant=n%2+1,id=n-4+NationalDeck.First;
                bool selected=book!=null&&(family?(repair?book.RepairChoice:book.DCChoice)==variant:deck!=null&&deck.Selected(id));
                bool supported=book!=null&&(family||deck!=null&&deck.Supported(id));
                bool locked=supported&&(family?book.FamilyLocked(repair,now):deck.Locked(id,now));
                string label=ChoiceLabel(a);
                float d=family?BattleConsumables.FamilySeconds(repair,variant):NationalDeck.Seconds(id),
                      c=family?BattleConsumables.FamilyCooldown(repair,variant):NationalDeck.Wait(id);
                if(book!=null){d=book.Seconds(n,false);c=book.Seconds(n,true);}
                Part p=choices[n];
                p.Image.color=!supported||locked?Dark:selected?Bright:Normal;
                string status=!supported?" · "+L("unsupported"):locked?" · "+L("locked"):"";
                Set(p.Caption,(timingOpen?(editing==n?"> ":""):(selected?"[x] ":"[ ] "))+L(label)+"\n"+L("duration")+" "+d.ToString("0.#")+"s / CD "+c.ToString("0.#")+"s"+status);
            }
            Set(timingMode.Caption,L(timingOpen?"loadoutTab":"timingTab"));
            if(timingOpen&&book!=null){
                int id=NationalDeck.First+editing-4;
                bool locked=editing<4?book.FamilyLocked(editing>=2,now):deck==null||!deck.Supported(id)||deck.Locked(id,now);
                for(int r=0;r<2;r++){
                    float value=book.Seconds(editing,r!=0);
                    Set(timeValues[r].Caption,L(r==0?"duration":"cooldown")+" "+value.ToString("0.#")+"s");
                    for(int j=0;j<6;j++){
                        float v=value+increments[j];
                        adjustments[6*r+j].Image.color=locked||v<1||v>(r==0?3600:7200)?Dark:Normal;
                    }
                }
            }
            Set(settingsTitle.Caption,L("hud")+" · "+L("sessionOnly"));
            Set(sizeSwitch.Caption,L("scale")+" "+(scaleIndex==0?"85%":scaleIndex==2?"120%":"100%"));
            Set(settingsFooter.Caption,book==null?L("ship"):choiceShip==ship&&Time.realtimeSinceStartup<choiceUntil?TrainerLocale.T(choiceFeedback):timingOpen?L("timingTab")+": "+L(ChoiceLabel(ChoiceFirst+editing)):L("loadoutHint"));
        }
        private static void Set(Text t,string s) { if(t.text!=s)t.text=s; }
        internal static void Tick()
        {
            if(root==null)Build(); if(!root.activeSelf)root.SetActive(true);
            if(pressed==0 && Time.realtimeSinceStartup-downAt>=.22f) dragging=true;
            if(dragging)position=startPosition+Mouse-downPoint;
            var ship=open?BattleConsumables.Selection():null;
            var book=BattleConsumables.View(ship);
            if(ship!=editingShip){editingShip=ship; editing=0; choiceFeedback="";choiceUntil=0;}
            Layout(book); Set(handle.Caption,open?"−":"+");
            if(!open)return;
            if(ship!=noteShip)noteAction=-1;
            bool has=book!=null&&BattleConsumables.HasContact();
            Paint(dc,book==null ? null : book.DC,has);
            Paint(repair,book==null ? null : book.Repair,has);
            bool allow=book!=null&&(MenuSystem.instance==null||MenuSystem.instance.selectType!=SelectType.Museum);
            for(int id=NationalDeck.First;id<=NationalDeck.Last;id++)
            {
                var slot=book==null||book.National==null?null:book.National.Slot(id);
                if(slot!=null)Paint(national[id-NationalDeck.First],slot,allow);
            }
            ShowTip(book,Mouse);
            if(settings)PaintChoices(book,ship);
        }
        private static void ShowTip(HullLedger book,Vector2 mouse)
        {
            if(settings&&timingOpen){Box(tip,0,0,0,0,false);return;}
            int hover=At(dc,mouse)?2:At(repair,mouse)?3:-1;
            if(hover<0)for(int id=NationalDeck.First;id<=NationalDeck.Last;id++)
                if(At(PartFor(id),mouse)){hover=id;break;}
            if(hover<0 && settings) for(int a=ChoiceFirst;a<=ChoiceLast;a++)
                if(At(PartFor(a),mouse)){hover=a;break;}
            if(dragging || TrainerInput.Visible && (TrainerInput.PickerOpen || TrainerInput.MainWindow.Contains(mouse)))hover=-1;
            if(noteAction!=hover)noteAction=-1; // leaving the pressed tile cancels feedback, including re-entry
            if(hover<0){ Box(tip,0,0,0,0,false);return; }
            bool feedback=noteAction==hover&&Time.realtimeSinceStartup<noteUntil;
            int which=hover;
            string key=ChoiceAction(which)?ChoiceLabel(which):which>=NationalDeck.First?SkillLabel(which):
               which==2?(book!=null&&book.Soviet?"soviet":"dc"):(book!=null&&book.British?"british":"repair");
            string name=L(key);
            string content=feedback?name+" · "+TrainerLocale.T(note):name;
            Set(tip.Caption,content);
            // A dedicated information band keeps the tooltip clear of the settings title and rows.
            if(settings){Box(tip,40,470,468,68,true);return;}
            float w=feedback?360:220,h=feedback?48:30;
            w=Mathf.Min(w,Screen.width/scale);
            Rect button=PartFor(which).Box;
            float x=Mathf.Clamp(position.x/scale+button.x+button.width*.5f-w*.5f,0,Screen.width/scale-w)-position.x/scale;
            float below=button.y+button.height+4;
            float y=position.y/scale+below+h<=Screen.height/scale ? below : button.y-h-4;
            y=Mathf.Clamp(position.y/scale+y,0,Mathf.Max(0,Screen.height/scale-h))-position.y/scale;
            Box(tip,x,y,w,h,true);
        }
        private static void Paint(Part p,SkillUse use,bool has)
        {
            float now=BattleConsumables.Now;
            var phase=use==null?SkillPhase.Spent:use.Phase(now);
            bool timed=phase==SkillPhase.Active||phase==SkillPhase.Cooldown;
            p.Image.color=phase==SkillPhase.Active ? Dark : phase==SkillPhase.Cooldown||phase==SkillPhase.Ready&&has ? Normal:Dark;
            p.Mask.gameObject.SetActive(timed);
            if(timed)
            {
                p.Mask.color=phase==SkillPhase.Active?Bright:Dark;
                p.Mask.rectTransform.anchorMax=new Vector2(use.RemainingFraction(now),1);
            }
            if(p.Icon!=null&&p.Icon.sprite!=null)
            {
                p.Icon.color=phase==SkillPhase.Active?IconActive:
                    phase==SkillPhase.Cooldown?IconCooldown:
                    phase==SkillPhase.Ready?(has?IconReady:IconMuted):IconSpent;
            }
            // Only the glyph, charges and state timer are printed on the square itself.
            Set(p.Count,use==null?"":use.Left.ToString());
            if(timed)
            {
                int total=Mathf.CeilToInt(use.Remaining(now)); Set(p.Timer,(total/60).ToString("00")+":"+(total%60).ToString("00"));
            }
            else Set(p.Timer,phase==SkillPhase.Spent&&use!=null?L("empty"):"");
        }
        private static Part PartFor(int a){ return a==Mode?timingMode:a>=AdjustFirst&&a<AdjustFirst+12?adjustments[a-AdjustFirst]:ChoiceAction(a)?choices[a-ChoiceFirst]:a>=NationalDeck.First&&a<=NationalDeck.Last?national[a-NationalDeck.First]:a==0?handle:a==1?gear:a==2?dc:a==3?repair:sizeSwitch; }
        private static bool At(Part p,Vector2 screen)
        {
            return p!=null && p.Root!=null && p.Root.gameObject.activeInHierarchy && p.Box.Contains((screen-position)/scale);
        }
        internal static bool Capture(Vector2 point)
        {
            if(root==null||!root.activeInHierarchy||!BattleConsumables.Running)return false;
            for(int i=0;i<national.Length;i++)if(At(national[i],point))return true;
            for(int i=0;i<choices.Length;i++)if(At(choices[i],point))return true;
            if(At(timingMode,point))return true;
            if(timingOpen)for(int i=0;i<adjustments.Length;i++)if(At(adjustments[i],point))return true;
            return pressed>=0 || released==Time.frameCount || At(handle,point)||At(gear,point)||At(dc,point)||At(repair,point)||At(sizeSwitch,point);
        }
        internal static void Down(int a)
        {
            if(!BattleConsumables.Running||pressed>=0)return;
            var p=Mouse;
            if(TrainerInput.Visible&&(TrainerInput.PickerOpen||TrainerInput.MainWindow.Contains(p)))return;
            pressed=a; downAt=Time.realtimeSinceStartup; downPoint=p; startPosition=position; dragging=false;
            pressedShip=a==2||a==3||a>=NationalDeck.First?BattleConsumables.Selection():null;
        }
        internal static void Up(int a)
        {
            if(pressed!=a)return;
            bool held=a==0&&(dragging||Time.realtimeSinceStartup-downAt>=.22f);
            var unit=pressedShip; bool click=At(PartFor(a),Mouse)&&!held;
            if(held)position=startPosition+Mouse-downPoint;
            Cancel(); released=Time.frameCount;
            if(!click||!BattleConsumables.Running)return;
            if(a==0){open=!open; if(!open){settings=false;timingOpen=false;noteAction=-1;}}
            else if(a==1){settings=!settings;timingOpen=false;choiceFeedback="";choiceUntil=0;}
            else if(a==4)scaleIndex=(scaleIndex+1)%3;
            else if(a==Mode){timingOpen=!timingOpen;choiceFeedback="";choiceUntil=0;}
            else if(a>=AdjustFirst&&a<AdjustFirst+12){
                if(!timingOpen||unit==null||unit!=BattleConsumables.Selection()||unit!=editingShip)return;
                var book=BattleConsumables.View(unit);if(book==null)return;
                int b=a-AdjustFirst;choiceShip=unit;choiceUntil=Time.realtimeSinceStartup+2.5f;
                choiceFeedback=book.Adjust(editing,b>=6,increments[b%6],BattleConsumables.Now);
            }
            else if(ChoiceAction(a))
            {
                var book=BattleConsumables.View(unit);
                int n=a-ChoiceFirst,variant=n%2+1,id=n-4+NationalDeck.First;
                if(timingOpen){
                    if(unit==null||unit!=BattleConsumables.Selection())return;
                    editing=n;choiceUntil=0;return;
                }
                bool repair=n>=2&&n<4;
                choiceShip=unit;choiceUntil=Time.realtimeSinceStartup+2.5f;
                choiceFeedback=book==null?"cons.ship":n<4?
                    BattleConsumables.ChooseFamily(unit,repair,(repair?book.RepairChoice:book.DCChoice)==variant?0:variant):
                    BattleConsumables.ChooseNational(unit,id,book.National!=null&&!book.National.Selected(id));
            }
            else {noteAction=a; noteShip=unit; note=a>=NationalDeck.First?BattleConsumables.UseNational(unit,a):BattleConsumables.Use(unit,a==3); noteUntil=Time.realtimeSinceStartup+2.5f;}
            Layout(BattleConsumables.View(BattleConsumables.Selection()));
        }
    }
}
