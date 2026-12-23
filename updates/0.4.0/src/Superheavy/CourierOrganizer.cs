using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using TMPro;
using HarmonyLib;
using static Japensou.NuclearOption.Superheavy.CourierManifest;

namespace Japensou.NuclearOption.Superheavy
{
    internal sealed class CourierOrganizer:MonoBehaviour
    {
        const int PW=1120,PH=710;
        const float S=32;
        UnitCargo bay;
        Airbase location;
        CanvasGroup hidden;
        float alpha;
        bool hits,interactive;
        RectTransform shade,panel,root,body,deck;
        TMP_FontAsset font;
        List<DeckItem> items;
        readonly List<UnitDefinition> catalog=new List<UnitDefinition>();
        readonly CourierSilhouettes icons=new CourierSilhouettes();
        int page,selected;
        UnitDefinition choice;
        string note;
        TMP_Text guidance;
        string resting;
        void Tip(string message){
            if(guidance)guidance.text=message??resting;
        }
        void RemoveOne(int index){
            if(index<0||index>=items.Count)return;
            items.RemoveAt(index);
            selected=Math.Min(selected>index?selected-1:selected,items.Count-1);
            note=null;Refresh();
        }
        void DrawManifest(){
            var list=Box(body,"CargoGroups",376,351,348,269,Section);
            var rows=new BayManifestRows(list,font,false,
                index=>{selected=index;Refresh();},RemoveOne,
                index=>{choice=items[index].Unit;UpdateList();if(choice==items[index].Unit)Insert(false);else Refresh();},
                index=>catalog.Contains(items[index].Unit),Tip);
            for(int i=0;i<items.Count;i++)rows.Include(items[i].Unit.jsonKey,items[i].Unit.unitName,items[i].Mass,i);
            rows.Show(items.Count,selected,true,true);
            Label(list,"Group mass includes retro kits",13,218,323,36,14,Mut);
        }
        static readonly Color Base=C(0x0a1b18), Section=C(0x112923),Mut=C(0x95b9aa),Ink=C(0xe6f8ea),Mint=C(0x8eebaf),Gold=C(0xf9ce7a),Dim=C(0x22443c),Error=C(0xff997d);
        static Color C(int v)=>new Color32((byte)(v>>16),(byte)(v>>8),(byte)v,255);
        RectTransform Box(Transform p,string id,float x,float y,float w,float h,Color color,bool ray=false)
        {
            var r=(RectTransform)new GameObject(id,typeof(RectTransform)).transform;
            r.SetParent(p,false);r.gameObject.layer=p.gameObject.layer;
            r.anchorMin=r.anchorMax=r.pivot=Vector2.up;r.anchoredPosition=new Vector2(x,-y);r.sizeDelta=new Vector2(w,h);
            if(color.a>0){var im=r.gameObject.AddComponent<Image>();im.color=color;im.raycastTarget=ray;}
            return r;
        }
        TMP_Text Label(Transform p,string value,float x,float y,float w,float h,float size,Color color,TextAlignmentOptions align=TextAlignmentOptions.MidlineLeft){
            var t=Box(p,"Text",x,y,w,h,Color.clear).gameObject.AddComponent<TextMeshProUGUI>();
            if(font)t.font=font;t.fontSize=size;t.color=color;t.text=value;t.alignment=align;t.raycastTarget=false;
            t.textWrappingMode=TextWrappingModes.NoWrap;t.overflowMode=TextOverflowModes.Ellipsis;t.richText=false;return t;
        }
        RectTransform ActionButton(Transform p,string id,string text,float x,float y,float w,float h,Action run,bool enabled=true,bool hot=false,Color? bg=null)
        {
            var r=Box(p,id,x,y,w,h,enabled?(bg??(hot?C(0x226748):Dim)):Section,true);
            var b=r.gameObject.AddComponent<Button>();b.targetGraphic=r.GetComponent<Image>();b.interactable=enabled;
            var colors=b.colors;colors.highlightedColor=new Color(1.28f,1.28f,1.28f);colors.pressedColor=Color.gray;colors.disabledColor=new Color(.76f,.76f,.76f);b.colors=colors;
            b.navigation=new Navigation{mode=Navigation.Mode.None};
            b.onClick.AddListener(()=>{note=null;run();});
            if(text.Length!=0)Label(r,text,2,0,w-4,h,15,enabled?Ink:C(0x688679),TextAlignmentOptions.Center);
            return r;
        }
        internal void Open(CargoManagerUI host,UnitCargo source,Airbase current)
        {
            bay=source;location=current;items=Read(bay);selected=items.Count-1;page=0;choice=null;note=null;
            font=host.GetComponentInChildren<TMP_Text>(true)?.font;
            root=(RectTransform)host.GetComponentInParent<Canvas>().rootCanvas.transform;
            hidden=host.GetComponent<CanvasGroup>();if(!hidden)hidden=host.gameObject.AddComponent<CanvasGroup>();
            alpha=hidden.alpha;hits=hidden.blocksRaycasts;interactive=hidden.interactable;
            hidden.alpha=0;hidden.blocksRaycasts=hidden.interactable=false;
            shade=Box(root,"CourierOverlay",0,0,0,0,new Color(.008f,.035f,.026f,.76f),true);
            shade.anchorMin=Vector2.zero;shade.anchorMax=Vector2.one;
            var canvas=shade.gameObject.AddComponent<Canvas>();canvas.overrideSorting=true;canvas.sortingOrder=3000;
            shade.gameObject.AddComponent<GraphicRaycaster>();
            panel=Box(shade,"CourierOrganizer",0,0,PW,PH,Base,true);
            panel.pivot=panel.anchorMin=panel.anchorMax=Vector2.one*.5f;
            Fit();Refresh();
        }
        void Fit(){
            float ratio=Mathf.Min((root.rect.width-16)/PW,(root.rect.height-16)/PH);
            panel.localScale=Vector3.one*Mathf.Clamp(ratio,.1f,1.55f);
        }
        void LateUpdate(){if(shade&&panel&&panel.parent==shade){if(!bay){CloseView();return;}Fit();}}
        void OnDisable()=>CloseView();
        internal void CloseView(){
            if(!shade&&!hidden)return;
            if(hidden){hidden.alpha=alpha;hidden.interactable=interactive;hidden.blocksRaycasts=hits;}
            hidden=null;
            if(shade){shade.gameObject.SetActive(false);Destroy(shade.gameObject);}
            shade=null;body=null;icons.Release();
        }
        void Close(){
            foreach(var w in FindObjectsByType<WeaponSelector>(FindObjectsSortMode.None))
                if(w.TryGetUnitCargo(out var u)&&u==bay){
                    AccessTools.Method(typeof(WeaponSelector),"ManageCargo").Invoke(w,null);return;
                }
            gameObject.SetActive(false);
        }
        void Save(){
            note=Check(items,bay,location,true);
            if(note==null&&Commit(bay,items)){Close();return;}
            note=note??"Cargo changed. Review the manifest and retry.";Refresh();
        }
        void UpdateList(){
            catalog.Clear();Catalog(bay,location,items,catalog);
            catalog.RemoveAll(t=>t.width>5||t.width<=0||t.length<=0||t.height<=0);
            if(!catalog.Contains(choice)){choice=catalog.FirstOrDefault();page=0;}
            else page=catalog.IndexOf(choice)/4;
            page=Mathf.Clamp(page,0,Math.Max(0,(catalog.Count-1)/4));
        }
        void Insert(bool fill){
            var unit=choice;int count=0;
            do{
                if(!unit||!catalog.Contains(unit))break;
                var t=new DeckItem{Unit=unit};
                if(!Add(items,t,bay))break;
                selected=items.IndexOf(t);count++;
                if(fill)UpdateList();
            }while(fill&&count<128);
            note=count==0?"No clear position. Move a load or use Auto arrange.":$"Added {count}  /  {unit.unitName}";
            Refresh();
        }
        void Arrange(){
            var next=new List<DeckItem>();
            foreach(var t in items){
                if(!Add(next,t.Copy(),bay)){note="No clear layout found. Kept your positions.";Refresh();return;}
            }
            items=next;selected=Mathf.Min(items.Count-1,selected);Refresh();
        }
        void Shift(int delta){
            var t=items[selected];items.RemoveAt(selected);selected+=delta;items.Insert(selected,t);Refresh();
        }
        void Metric(string name,string value,int x,int w){
            Label(body,name,x,17,w,17,13,Mut);Label(body,value,x,35,w,28,20,Ink);
        }
        void Refresh(){
            if(body){body.gameObject.SetActive(false);Destroy(body.gameObject);}
            body=Box(panel,"Contents",0,0,PW,PH,Color.clear);
            UpdateList();
            var issue=Check(items,bay,location,true);
            float mass=items.Sum(t=>t.Mass),area=items.Sum(t=>t.W*t.L)/(Length*Width);
            float cg=mass>0?items.Sum(t=>t.Mass*t.Box.center.x)/mass:0;
            float side=mass>0?items.Sum(t=>t.Mass*t.Box.center.y)/mass-Width/2:0;
            Box(body,"Spine",32,22,4,37,Mint);
            Label(body,"JFD-28   /   COURIER",48,15,284,18,13,Mint);
            Label(body,"Cargo Organizer",47,32,310,32,26,Ink);
            Metric("PAYLOAD", $"{mass/1000:0.0} / {bay.CargoLimits.massLimit/1000:0} t",384,194);
            Metric("DECK USED",$"{area:P0}",588,135);
            Metric("CARGO CG   /   FROM FRONT",mass>0?$"{cg:0.0} m   /   {Math.Abs(side):0.0} m {(Math.Abs(side)<.05f?"CTR":side>0?"STBD":"PORT")}":"--",728,276);
            ActionButton(body,"Close","X",1048,23,40,36,Close);
            Box(body,"Divider",32,76,1056,1,Dim);
            Label(body,$"FWD     /     {Length:0.00} x {Width:0.00} m",48,84,330,25,14,Mut);
            Label(body,"Drag to position     /     Numbers show release order",370,84,450,25,14,Mut,TextAlignmentOptions.Center);
            Label(body,"AFT    /    RAMP  >",876,84,195,25,14,Mint,TextAlignmentOptions.MidlineRight);
            deck=Box(body,"Deck",48,119,Length*S,Width*S,C(0x102d26));
            for(int i=0;i<=31;i++)Box(deck,"Station",i*S,0,1,Width*S,i%5==0?C(0x305047):C(0x193931));
            for(int j=-3;j<=3;j++)Box(deck,"Lane",0,(Width/2+j)*S,Length*S,1,j==0?C(0x41665b):C(0x193931));
            Box(deck,"Ramp",Length*S,.55f*S,4,5*S,Mint);
            for(int i=0;i<=30;i+=5)Label(body,i+" m",49+i*S,318,55,20,12,Mut);
            for(int i=0;i<items.Count;i++)DrawLoad(i);
            if(items.Count==0)Label(deck,"Choose a unit below to start loading",0,0,Length*S,Width*S,18,Mut,TextAlignmentOptions.Center);
            if(mass>0)Box(deck,"Balance",cg*S-2,-7,4,7,Gold);
            DrawCatalog();DrawSelection();DrawManifest();
            Box(body,"Divider",32,635,1056,1,Dim);
            var message=issue??note;
            Label(body,message??"Ready   /   Release lanes clear",32,643,706,24,15,issue!=null?Error:Mint);
            resting="Select to edit   /   Drag to move   /   Right-click to remove one";
            guidance=Label(body,resting,32,670,706,22,14,Mut);
            ActionButton(body,"Cancel","Cancel",748,650,120,40,Close);
            ActionButton(body,"Apply","Apply to loadout",880,650,208,40,Save,issue==null,true);
        }
        void DrawLoad(int i){
            var t=items[i];bool active=selected==i;
            var color=t.Retro?Gold:Mint;
            var r=Box(deck,"Load"+(i+1),t.X*S,t.Y*S,t.L*S,t.W*S,active?color:C(0x477266),true);
            float w=t.L*S,h=t.W*S,b=active?2:1;
            Box(r,"Bed",b,b,w-b*2,h-b*2,t.Retro?C(0x433d2b):C(0x193d33));
            Sprite sprite=null;
            try{sprite=icons.Get(t.Unit);}
            catch(Exception ex){Debug.LogWarning("Courier cargo thumbnail unavailable for "+t.Unit.jsonKey+": "+ex.Message);}
            if(sprite){
                var img=Box(r,"Silhouette",4,3,w-8,h>55?h-20:h-6,active?color:color*.86f).GetComponent<Image>();
                img.rectTransform.pivot=Vector2.one*.5f;img.rectTransform.anchoredPosition=new Vector2(w*.5f,h>55?7-h*.5f:-h*.5f);
                img.sprite=sprite;img.preserveAspect=true;
                if(h>55&&w>58)Label(r,t.Unit.unitName,5,h-20,w-(t.Retro?37:10),18,12,Ink,TextAlignmentOptions.Center);
            }else Label(r,t.Unit.unitName,4,0,w-8,h,13,color,TextAlignmentOptions.Center);
            Box(r,"Badge",b,b,25,21,Base);
            Label(r,(i+1).ToString("00"),b,b,25,21,14,color,TextAlignmentOptions.Center);
            if(t.Retro){Box(r,"Kit",w-29,h-20,27,18,Base);Label(r,"RK",w-29,h-20,27,18,13,Gold,TextAlignmentOptions.Center);}
            var events=r.gameObject.AddComponent<EventTrigger>();
            void Hook(EventTriggerType kind,Action<PointerEventData> f){
                var entry=new EventTrigger.Entry{eventID=kind};
                entry.callback.AddListener(d=>f((PointerEventData)d));events.triggers.Add(entry);
            }
            Vector2 offset=Vector2.zero;
            Vector2 Local(PointerEventData e){
                RectTransformUtility.ScreenPointToLocalPointInRectangle(deck,e.position,e.pressEventCamera,out var v);
                return v;
            }
            Hook(EventTriggerType.PointerEnter,d=>Tip($"{t.Unit.unitName}   /   Drop {i+1} of {items.Count}   /   {(t.Retro?"RK":"Parachute")}   /   Right-click to remove"));
            Hook(EventTriggerType.PointerExit,d=>Tip(null));
            Hook(EventTriggerType.PointerDown,d=>{if(d.button!=PointerEventData.InputButton.Left)return;offset=Local(d)-r.anchoredPosition;selected=i;note=null;r.SetAsLastSibling();});
            Hook(EventTriggerType.Drag,d=>{if(d.button!=PointerEventData.InputButton.Left)return;
                var v=Local(d)-offset;
                t.X=Mathf.Clamp(Mathf.Round(v.x*10/S)*.1f,0,Length-t.L);
                t.Y=Mathf.Clamp(Mathf.Round(-v.y*10/S)*.1f,0,Width-t.W);
                r.anchoredPosition=new Vector2(t.X*S,-t.Y*S);
                r.GetComponent<Image>().color=items.Any(o=>o!=t&&t.Box.Overlaps(o.Box))?Error:color;
            });
            Hook(EventTriggerType.PointerUp,d=>{if(d.button==PointerEventData.InputButton.Left)Refresh();});
            Hook(EventTriggerType.PointerClick,d=>{if(d.button==PointerEventData.InputButton.Right)RemoveOne(i);});
        }
        void DrawCatalog(){
            var p=Box(body,"Catalog",32,351,334,269,Section);
            int pages=Mathf.Max(1,(catalog.Count+3)/4);
            var scroll=p.gameObject.AddComponent<EventTrigger>();
            var wheel=new EventTrigger.Entry{eventID=EventTriggerType.Scroll};
            wheel.callback.AddListener(d=>{
                int next=Mathf.Clamp(page- Math.Sign(((PointerEventData)d).scrollDelta.y),0,pages-1);
                if(next!=page){page=next;choice=catalog[page*4];Refresh();}
            });
            scroll.triggers.Add(wheel);p.GetComponent<Image>().raycastTarget=true;
            Label(p,$"Available   /   {catalog.Count}",12,9,177,28,17,Ink);
            ActionButton(p,"PrevPage","<",191,9,30,28,()=>{page--;choice=catalog[page*4];Refresh();},page>0);
            Label(p,$"{page+1} / {pages}",221,9,71,28,14,Mut,TextAlignmentOptions.Center);
            ActionButton(p,"NextPage",">",292,9,30,28,()=>{page++;choice=catalog[page*4];Refresh();},page+1<pages);
            if(catalog.Count==0)Label(p,"No eligible cargo in stock",12,58,310,40,16,Mut);
            for(int k=0;k<4&&page*4+k<catalog.Count;k++){
                var u=catalog[page*4+k];bool active=choice==u;
                var row=ActionButton(p,"Pick_"+u.jsonKey,"",12,47+40*k,310,37,()=>{choice=u;Refresh();},true,false,active?Dim:Base);
                if(active)Box(row,"Stripe",0,0,3,38,Mint);
                Label(row,u.unitName,8,0,163,37,15,active?Mint:Ink);
                var hover=row.gameObject.AddComponent<EventTrigger>();
                var enter=new EventTrigger.Entry{eventID=EventTriggerType.PointerEnter};
                enter.callback.AddListener(_=>Tip($"{u.unitName}   /   {u.length:0.0} × {u.width:0.0} × {u.height:0.0} m   /   {u.mass/1000:0.00} t"));
                var leave=new EventTrigger.Entry{eventID=EventTriggerType.PointerExit};
                leave.callback.AddListener(_=>Tip(null));hover.triggers.Add(enter);hover.triggers.Add(leave);
                Label(row,$"{u.mass/1000:0.0} t",175,0,62,37,14,Ink,TextAlignmentOptions.MidlineRight);
                if(u is VehicleDefinition vehicle&&location&&location.CurrentHQ&&!location.CurrentHQ.ignoreCargoSupply&&GameManager.gameState!=GameState.Editor)
                    Label(row,$"{location.CurrentHQ.GetVehicleSupplyRemaining(vehicle)-items.Count(t=>t.Unit==u)} left",236,0,67,37,13,Mut,TextAlignmentOptions.MidlineRight);
            }
            ActionButton(p,"Add","+ Add",12,218,139,36,()=>Insert(false),choice,true);
            ActionButton(p,"Fill","Fill available",159,218,163,36,()=>Insert(true),choice);
        }
        void DrawSelection(){
            var p=Box(body,"Selection",734,351,354,269,Section);
            var t=items.ElementAtOrDefault(selected);
            Label(p,t==null?"No load selected":$"{selected+1:00}    {t.Unit.unitName}",12,8,229,32,17,Ink);
            ActionButton(p,"Remove","Remove",248,10,94,30,()=>RemoveOne(selected),t!=null);
            Label(p,t==null?"Click a load to edit its delivery.":$"{t.Mass/1000:0.00} t  /  FWD {t.X:0.0} m  /  PORT {t.Y:0.0} m",12,45,333,23,14,Mut);
            Label(p,"Delivery",12,80,76,36,14,Mut);
            ActionButton(p,"Chute","Parachute",91,80,118,36,()=>{t.Retro=false;Refresh();},t!=null,t!=null&&!t.Retro);
            var kit=t!=null?SuperheavySpatialCargoRuntime.Kit(t.Unit):0;
            ActionButton(p,"Retro",kit>0?$"RK  +{kit/1000:0.00} t":"Retro kit",216,80,126,36,()=>{t.Retro=true;Refresh();},kit>0,t!=null&&t.Retro);
            Label(p,"Release",12,128,76,36,14,Mut);
            ActionButton(p,"Earlier","< Earlier",91,128,118,36,()=>Shift(-1),selected>0);
            ActionButton(p,"Later","Later >",216,128,126,36,()=>Shift(1),selected>=0&&selected<items.Count-1);
            Label(p,$"{items.Count} loaded     /     Retro kits    {items.Count(z=>z.Retro)}",12,177,331,25,14,Mut);
            ActionButton(p,"Arrange","Auto arrange",12,218,163,36,Arrange,items.Count>0);
            ActionButton(p,"Clear","Clear deck",182,218,160,36,()=>{items.Clear();selected=-1;Refresh();},items.Count>0);
        }
    }
}



