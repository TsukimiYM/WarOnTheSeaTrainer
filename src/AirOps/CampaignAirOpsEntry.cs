using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using WorldMapStrategyKit;

namespace WotsAirOps {
    // Attached only to a live player campaign UI. No global shortcut, no changes to native serialized objects.
    public sealed class CampaignAirOpsEntry : MonoBehaviour {
        CampaignInterface ui; CampaignManager manager; CampaignAirWorld world;
        CampaignAirViewModel vm; CampaignAirOpsWindow window; int epoch=-1; DateTime last; bool sampled;
        float nextRefresh; GameObject buttonRoot,shade,overlayRoot; Text entryLabel; Transform buttonParent;
        readonly Vector3[] entryCorners=new Vector3[4];
        string starting=""; GameObjectAnimator prior; float previousScan;
        int closeFrame=-1;bool mapHeld,drag,zoom,keys,other; WMSK heldMap; GameObject priorSelection;
        static CampaignAirOpsEntry current;static int faultEpoch=int.MinValue;
        public static bool Frame(CampaignInterface sender) {
            int e=AirOpsCampaignBridge.SessionEpoch;
            try {
                if(sender==null||!AirOpsCampaignBridge.IsInitialized||AirOpsCampaignBridge.HasPreservedUnknownVersion||faultEpoch==e){
                    if(current!=null)current.Teardown();return false;
                }
                if(current==null||current.ui!=sender) {
                    current=sender.GetComponent<CampaignAirOpsEntry>();
                    if(current==null)current=sender.gameObject.AddComponent<CampaignAirOpsEntry>();current.ui=sender;
                }
                current.Pump(e);return current.vm!=null&&(current.vm.isOpen||current.closeFrame>=0);
            } catch(Exception ex) {
                faultEpoch=e;
                Debug.LogWarning("[WotsAirOps] Campaign UI disabled for this session: "+ex);
                if(current!=null)current.Teardown();return false;
            }
        }
        void Pump(int e) {
            if(closeFrame>=0 && Time.frameCount>closeFrame+1 && !Input.GetMouseButton(0) && !Input.GetMouseButton(1)){ReleaseInput();closeFrame=-1;}
            manager=CampaignManager.instance;if(manager==null||manager.campaignData==null)return;
            if(e!=epoch||vm==null) {
                Teardown();epoch=e;world=new CampaignAirWorld(manager);
                vm=new CampaignAirViewModel(AirOpsCampaignBridge.Ledger,new CampaignAirQueue(AirOpsCampaignBridge.Ledger,world));
                window=new CampaignAirOpsWindow(vm,OnAction,Hide,ToggleClock);sampled=false;nextRefresh=0;previousScan=-1;
            }
            var now=ui.dateTime;double elapsed=sampled?(now-last).TotalSeconds:0;sampled=true;last=now;
            bool active=vm.ledger.ActiveTasks.Count!=0;
            bool commitDue=false;
            if(active&&elapsed>0)foreach(var t in vm.ledger.ActiveTasks)
                if(CampaignAirQueue.Ours(t)&&!CampaignAirQueue.Flying(t)&&t.remainingSeconds<=elapsed&&string.IsNullOrEmpty(t.waitReason)){commitDue=true;break;}
            if(commitDue||(Time.unscaledTime>=nextRefresh&&(active||vm.isOpen))){Refresh();nextRefresh=Time.unscaledTime+1;}
            if(elapsed>=0&&active)vm.queue.Tick((float)elapsed);
            bool modal=(ui.panelTabs!=null&&ui.panelTabs.Length>2&&ui.panelTabs[2]!=null&&ui.panelTabs[2].activeInHierarchy)
                || (EngagementPanel.instance!=null&&EngagementPanel.instance.gameObject.activeInHierarchy);
            if(modal){if(vm.isOpen)Hide();if(buttonRoot!=null)buttonRoot.SetActive(false);if(overlayRoot!=null)overlayRoot.SetActive(false);
                return;}
            if(ui.currentMapObject!=prior||Time.unscaledTime>=previousScan) {
                if(prior!=ui.currentMapObject&&ui.currentMapObject!=null)Refresh();
                prior=ui.currentMapObject;var t=SelectedGroup();starting=t==null?CampaignAirWorld.StartingPlatform(ui):t.homePlatformId;previousScan=Time.unscaledTime+.25f;
            }
            if(!string.IsNullOrEmpty(starting)) {
                var label=SelectedGroup()!=null?ui.mobileMapText:(AirPlatformId.IsAirfield(starting)?ui.dataPanelText:ui.mobileMapText);
                if(label!=null && label.transform.parent!=null && label.gameObject.activeInHierarchy) {
                    var card=label.transform.parent;
                    RectTransform canvas;
                    Transform host=EntryParent(card,out canvas);
                    if(buttonRoot==null||buttonParent!=card||buttonRoot.transform.parent!=host) {
                        Drop(buttonRoot);buttonParent=card;
                        var button=MakeButton(host,"AirOpsEntry",OpenFromSelection,label.font,out entryLabel);buttonRoot=button.gameObject;
                        var r=(RectTransform)buttonRoot.transform;
                        r.anchorMin=r.anchorMax=Vector2.one;
                        r.sizeDelta=new Vector2(92,24);
                    }
                    PlaceOutsideCard((RectTransform)buttonRoot.transform,canvas);
                    entryLabel.text=AirOpsStrings.T("title");buttonRoot.SetActive(!vm.isOpen);
                }else if(buttonRoot!=null)buttonRoot.SetActive(false);
            }else if(buttonRoot!=null)buttonRoot.SetActive(false);
            if(overlayRoot!=null&&!overlayRoot.activeSelf)overlayRoot.SetActive(true);

        }
        static Transform EntryParent(Transform card,out RectTransform canvas){
            Transform host=card;
            canvas=null;
            for(var t=card;t!=null;t=t.parent){
                if(t.GetComponent<Canvas>()!=null)canvas=t as RectTransform;
                var mask=t.GetComponent<Mask>();
                var clip=t.GetComponent<RectMask2D>();
                if((mask!=null&&mask.enabled)||(clip!=null&&clip.enabled)){
                    if(t.parent is RectTransform)host=t.parent;
                }
            }
            return host;
        }
        void PlaceOutsideCard(RectTransform r,RectTransform canvas){
            // If a mask forced reparenting, express the card's top right in the new anchor space.
            Vector2 corner=Vector2.zero;
            var card=buttonParent as RectTransform;
            var host=r.parent as RectTransform;
            if(card!=null&&host!=null&&host!=card){
                card.GetWorldCorners(entryCorners);
                var p=host.InverseTransformPoint(entryCorners[2]);
                corner=new Vector2(p.x-host.rect.xMax,p.y-host.rect.y-host.rect.height);
            }
            r.pivot=new Vector2(1,0);
            r.anchoredPosition=corner+new Vector2(0,2);
            if(canvas==null)return;
            r.GetWorldCorners(entryCorners);
            float top=Mathf.Max(canvas.InverseTransformPoint(entryCorners[1]).y,canvas.InverseTransformPoint(entryCorners[2]).y);
            if(top>canvas.rect.y+canvas.rect.height){
                r.pivot=new Vector2(0,1);
                r.anchoredPosition=corner+new Vector2(4,0);
            }
        }
        CampaignAirTask SelectedGroup(){
            if(ui==null||ui.currentMapObject==null||ui.currentMapObject.type!=1||ui.mobileMapText==null||!ui.mobileMapText.gameObject.activeInHierarchy||
               ui.mobileMapAirToolbars==null||ui.mobileMapAirToolbars.Length<2||ui.mobileMapAirToolbars[1]==null||!ui.mobileMapAirToolbars[1].activeInHierarchy)return null;
            return NativeCampaignFlights.TaskFor(ui.currentMapObject.mobileMapObject);
        }
        void Refresh(){AirOpsCampaignBridge.ReconcilePlatformsWithCampaign(manager);}
        void OpenFromSelection(){
            if(vm==null||ui==null)return;Refresh();var t=SelectedGroup();if(t!=null){OpenGroup(t.taskId);return;}string id=CampaignAirWorld.StartingPlatform(ui);if(vm.Open(id))Show();
        }
        void OpenGroup(string id){if(vm!=null && vm.OpenTask(id)){Refresh();Show();}}
        void OnAction(CampaignAirCommand cmd){Refresh();vm.Run(cmd);nextRefresh=Time.unscaledTime+1;}
        void ToggleClock(){ui.TogglePauseCampaign();}
        void EnsureOverlay(){
            if(overlayRoot!=null)return;
            overlayRoot=new GameObject("AirOpsCampaignOverlay",typeof(RectTransform),typeof(Canvas),typeof(GraphicRaycaster));
            // Top-level overlay uses physical screen coordinates even when the native UI Canvas is scaled.
            var canvas=overlayRoot.GetComponent<Canvas>();canvas.renderMode=RenderMode.ScreenSpaceOverlay;canvas.sortingOrder=30100;
            shade=new GameObject("ModalRaycastShield",typeof(RectTransform),typeof(Image));shade.transform.SetParent(overlayRoot.transform,false);
            var rt=(RectTransform)shade.transform;rt.anchorMin=Vector2.zero;rt.anchorMax=Vector2.one;rt.offsetMin=rt.offsetMax=Vector2.zero;
            shade.GetComponent<Image>().color=new Color(0,0,0,.001f);shade.SetActive(false);
        }
        void Show(){
            closeFrame=-1;EnsureOverlay();shade.SetActive(true);shade.transform.SetAsLastSibling();if(buttonRoot!=null)buttonRoot.SetActive(false);
            if(!mapHeld&&ui.map!=null){heldMap=ui.map;drag=heldMap.allowUserDrag;zoom=heldMap.allowUserZoom;keys=heldMap.allowUserKeys;other=heldMap.respectOtherUI;
                heldMap.allowUserDrag=false;heldMap.allowUserZoom=false;heldMap.allowUserKeys=false;heldMap.respectOtherUI=true;mapHeld=true;}
            if(EventSystem.current!=null){priorSelection=EventSystem.current.currentSelectedGameObject;EventSystem.current.SetSelectedGameObject(null);}
        }
        void Hide(){
            if(vm!=null && vm.isOpen){vm.Close();closeFrame=Time.frameCount;}
            previousScan=-1;
        }
        void ReleaseInput(){
            if(shade!=null)shade.SetActive(false);
            if(mapHeld&&heldMap!=null){heldMap.allowUserDrag=drag;heldMap.allowUserZoom=zoom;heldMap.allowUserKeys=keys;heldMap.respectOtherUI=other;}
            mapHeld=false;heldMap=null;
            if(priorSelection!=null && priorSelection.activeInHierarchy && EventSystem.current!=null)EventSystem.current.SetSelectedGameObject(priorSelection);
            priorSelection=null;
        }
        static Button MakeButton(Transform parent,string name,UnityEngine.Events.UnityAction action,Font font,out Text label){
            var go=new GameObject(name,typeof(RectTransform),typeof(Image),typeof(Button));go.transform.SetParent(parent,false);
            var b=go.GetComponent<Button>();var img=go.GetComponent<Image>();img.color=new Color(.17f,.19f,.22f,.96f);b.targetGraphic=img;b.onClick.AddListener(action);
            var textGo=new GameObject("Label",typeof(RectTransform),typeof(Text));textGo.transform.SetParent(go.transform,false);
            var r=(RectTransform)textGo.transform;r.anchorMin=Vector2.zero;r.anchorMax=Vector2.one;r.offsetMin=r.offsetMax=Vector2.zero;
            label=textGo.GetComponent<Text>();label.raycastTarget=false;label.font=font!=null?font:Resources.GetBuiltinResource<Font>("Arial.ttf");
            label.color=new Color(.88f,.60f,.33f,1f);label.alignment=TextAnchor.MiddleCenter;label.fontSize=13;label.resizeTextForBestFit=true;label.resizeTextMinSize=10;label.resizeTextMaxSize=14;
            return b;
        }
        void OnGUI(){
            if(vm==null||!vm.isOpen||ui==null||!ui.enabled||!AirOpsCampaignBridge.IsInitialized)return;
            Font font=ui.dataPanelText!=null&&ui.dataPanelText.font!=null?ui.dataPanelText.font:(ui.mobileMapText==null?null:ui.mobileMapText.font);
            window.Draw(font);
        }
        void LateUpdate(){
            if(vm==null)return;
            if(ui==null||!ui.isActiveAndEnabled||!LoadScreen.loadComplete||epoch!=AirOpsCampaignBridge.SessionEpoch){Teardown();return;}
        }
        static void Drop(GameObject go){if(go!=null){go.SetActive(false);UnityEngine.Object.Destroy(go);}}
        void Teardown(){Hide();ReleaseInput();closeFrame=-1;Drop(buttonRoot);Drop(overlayRoot);buttonRoot=shade=overlayRoot=null;buttonParent=null;
            if(window!=null)window.Dispose();window=null;vm=null;starting="";prior=null;epoch=-1;sampled=false;}
        void OnDisable(){Teardown();}
        void OnDestroy(){Teardown();if(current==this)current=null;}
    }
}
