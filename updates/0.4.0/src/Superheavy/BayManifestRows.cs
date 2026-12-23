using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;

namespace Japensou.NuclearOption.Superheavy
{
    // Read-only grouping of the draft. Indices always point to the physical release order.
    internal sealed class BayManifestRows
    {
        sealed class Group {
            internal string Name;
            internal float Mass;
            internal readonly List<int> Members = new List<int>();
        }
        sealed class Row {
            internal Button Pick, Minus, Plus;
            internal TMP_Text Name, Count, Mass;
            internal Group Group;
        }
        readonly List<Group> groups = new List<Group>();
        readonly Dictionary<string,Group> lookup = new Dictionary<string,Group>(StringComparer.Ordinal);
        readonly Row[] rows = new Row[4];
        readonly Button prev, next;
        readonly TMP_Text heading, pageText, empty;
        readonly Action<int> select, remove, add;
        readonly Action<string> tip;
        readonly Func<int,bool> canAdd;
        bool unlocked;
        int page, selected;
        static Color Tint(int rgb) => new Color32((byte)(rgb>>16),(byte)(rgb>>8),(byte)rgb,255);
        static readonly Color Ink=Tint(0xe4f5eb), Mint=Tint(0x98ebbb), Muted=Tint(0x93b5aa);
        internal BayManifestRows(RectTransform root,TMP_FontAsset font,bool compact,
            Action<int> select,Action<int> remove,Action<int> add,Func<int,bool> canAdd,Action<string> tip)
        {
            this.select=select;this.remove=remove;this.add=add;this.canAdd=canAdd;this.tip=tip;
            float width=root.rect.width;
            RectTransform Box(Transform parent,string name,float x,float y,float w,float h){
                var r=(RectTransform)new GameObject(name,typeof(RectTransform)).transform;
                r.SetParent(parent,false);r.gameObject.layer=parent.gameObject.layer;
                r.anchorMin=r.anchorMax=r.pivot=Vector2.up;r.anchoredPosition=new Vector2(x,-y);
                r.sizeDelta=new Vector2(w,h);return r;
            }
            TMP_Text Text(Transform parent,string value,float x,float y,float w,float h,float size,Color tint,TextAlignmentOptions align){
                var label=Box(parent,"Label",x,y,w,h).gameObject.AddComponent<TextMeshProUGUI>();
                if(font)label.font=font;
                label.textWrappingMode=TextWrappingModes.NoWrap;label.overflowMode=TextOverflowModes.Ellipsis;
                label.richText=false;label.raycastTarget=false;label.fontSize=size;label.color=tint;label.alignment=align;label.text=value;
                return label;
            }
            Button Key(string name,string value,float x,float y,float w,float h,int rgb,Action click,Func<string> hint=null){
                var rect=Box(root,name,x,y,w,h);
                var image=rect.gameObject.AddComponent<Image>();image.color=Tint(rgb);
                var btn=rect.gameObject.AddComponent<Button>();btn.targetGraphic=image;
                btn.navigation=new Navigation{mode=Navigation.Mode.None};
                var scheme=btn.colors;scheme.highlightedColor=new Color(1.3f,1.3f,1.3f);scheme.disabledColor=new Color(.65f,.65f,.65f,.48f);btn.colors=scheme;
                btn.onClick.AddListener(()=>{tip(null);click();});
                if(value.Length>0)Text(rect,value,0,0,w,h,20,Ink,TextAlignmentOptions.Center);
                if(hint!=null){
                    var events=rect.gameObject.AddComponent<EventTrigger>();
                    void On(EventTriggerType kind,Action action){
                        var entry=new EventTrigger.Entry{eventID=kind};entry.callback.AddListener(_=>action());events.triggers.Add(entry);
                    }
                    On(EventTriggerType.PointerEnter,()=>tip(hint()));
                    On(EventTriggerType.PointerExit,()=>tip(null));
                }
                return btn;
            }
            float start=compact?37:47,h=compact?31:37;
            heading=Text(root,"",12,1,width-145,start-3,17,Mint,TextAlignmentOptions.MidlineLeft);
            prev=Key("GroupPrevious","<",width-124,5,29,27,0x204139,()=>{page--;Paint();});
            next=Key("GroupNext",">",width-40,5,29,27,0x204139,()=>{page++;Paint();});
            pageText=Text(root,"",width-95,5,55,27,13,Muted,TextAlignmentOptions.Center);
            empty=Text(root,"No items loaded",12,start+10,width-24,34,16,Muted,TextAlignmentOptions.Center);
            for(int i=0;i<rows.Length;i++){
                var r=rows[i]=new Row();float y=start+i*(h+3), w=width-22-2*(h+2);
                r.Pick=Key("GroupPick"+i,"",11,y,w,h,0x1b3933,()=>{
                    var list=r.Group.Members;
                    select(list[(list.IndexOf(selected)+1)%list.Count]);
                },()=>r.Group?.Name+"   /   Select next matching item");
                r.Name=Text(r.Pick.transform,"",8,0,w-121,h,15,Ink,TextAlignmentOptions.MidlineLeft);
                r.Count=Text(r.Pick.transform,"",w-112,0,40,h,14,Mint,TextAlignmentOptions.MidlineRight);
                r.Mass=Text(r.Pick.transform,"",w-70,0,65,h,14,Ink,TextAlignmentOptions.MidlineRight);
                int Last()=>r.Group.Members[r.Group.Members.Count-1];
                r.Minus=Key("GroupMinus"+i,"-",13+w,y,h,h,0x943c3a,()=>remove(Last()),
                    ()=>r.Group==null?null:$"Remove #{Last()+1}   /   Last {r.Group.Name} in the order");
                r.Plus=Key("GroupPlus"+i,"+",15+w+h,y,h,h,0x267451,()=>add(Last()),
                    ()=>r.Group==null?null:"Add one   /   "+r.Group.Name);
            }
        }
        internal void Reset(){
            groups.Clear();lookup.Clear();tip(null);
        }
        internal void Include(string id,string title,float mass,int index){
            if(!lookup.TryGetValue(id,out var g)){
                g=new Group{Name=title};lookup.Add(id,g);groups.Add(g);
            }
            g.Mass+=mass;g.Members.Add(index);
        }
        internal void Show(int count,int current,bool enabled,bool follow=false){
            bool changed=selected!=current;
            selected=current;unlocked=enabled;heading.text="LOADED   "+count;
            if(follow||changed){
                int group=current<0?-1:groups.FindIndex(g=>g.Members.Contains(current));
                page=group<0?0:group/rows.Length;
            }
            Paint();
        }
        void Paint(){
            int max=Math.Max(0,(groups.Count-1)/rows.Length);
            page=Mathf.Clamp(page,0,max);empty.gameObject.SetActive(groups.Count==0);
            prev.gameObject.SetActive(max>0);next.gameObject.SetActive(max>0);
            prev.interactable=page>0;next.interactable=page<max;
            pageText.text=max>0?$"{page+1}/{max+1}":"";
            for(int i=0;i<rows.Length;i++){
                var r=rows[i];int n=page*rows.Length+i;bool visible=n<groups.Count;
                r.Pick.gameObject.SetActive(visible);r.Minus.gameObject.SetActive(visible);r.Plus.gameObject.SetActive(visible);
                r.Group=visible?groups[n]:null;if(!visible)continue;
                var g=r.Group;bool active=g.Members.Contains(selected);
                r.Pick.image.color=Tint(active?0x2b5548:0x193731);
                r.Name.text=g.Name;r.Name.color=active?Mint:Ink;
                r.Count.text="x"+g.Members.Count;r.Mass.text=$"{g.Mass/1000f:0.0} t";
                r.Pick.interactable=r.Minus.interactable=unlocked;
                r.Plus.interactable=unlocked&&canAdd(g.Members[0]);
            }
        }
    }
}
