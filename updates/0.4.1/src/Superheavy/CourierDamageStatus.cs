using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace Japensou.NuclearOption.CurrentDamage
{
    // The authored eight-engine HUD resized the native failure containers but
    // retained the donor caption offsets and a sprite-less red Image. Several
    // active warnings therefore merged into a solid rectangle over the nose.
    internal static class CourierDamageStatus
    {
        internal static void Install(Harmony harmony)=>harmony.CreateClassProcessor(typeof(Initialize)).Patch();
        internal static void Apply(StatusDisplay display,Aircraft aircraft)
        {
            string key=aircraft?.definition?.jsonKey;
            if(key!="jp_superheavy_ground_test"&&key!="jp_bg280_bomber"
#if AAC29_CARRIER
                &&key!=Aac29Carrier.Key
#endif
            )return;
            var warnings=AccessTools.Field(typeof(StatusDisplay),"failureIndicators").GetValue(display) as List<GameObject>;
            if(warnings==null)return;
            foreach(var warning in warnings)
            {
                if(!warning)continue;
                bool engine=false;for(int i=1;i<=8;i++)if(warning.name=="ENGINE "+i.ToString("D2")+" FIRE"){engine=true;break;}
#if AAC29_CARRIER
                if(!engine && Aac29Carrier.Is(aircraft))engine=warning.name.StartsWith("GE9X ",StringComparison.Ordinal);
#endif
                if(!engine)continue;
                var caption=warning.GetComponentInChildren<Text>(true);
                if(!caption||!caption.font)continue; // Never remove the only available warning graphic.
                var image=warning.GetComponent<Image>();
                if(image&&!image.sprite&&!image.overrideSprite)image.enabled=false;
                var rect=caption.rectTransform;rect.anchorMin=Vector2.zero;rect.anchorMax=Vector2.one;rect.pivot=Vector2.one*.5f;
                rect.offsetMin=new Vector2(2,0);rect.offsetMax=new Vector2(-2,0);rect.localScale=Vector3.one;rect.localRotation=Quaternion.identity;
                caption.alignment=TextAnchor.MiddleLeft;caption.horizontalOverflow=HorizontalWrapMode.Overflow;caption.verticalOverflow=VerticalWrapMode.Overflow;
                caption.raycastTarget=false;
            }
        }
        [HarmonyPatch(typeof(StatusDisplay),nameof(StatusDisplay.Initialize))]
        private static class Initialize
        {
#if AAC29_CARRIER
            private static void Prefix(Aircraft __0, List<GameObject> ___failureIndicators)
            {
                if (!Aac29Carrier.Is(__0) || ___failureIndicators == null) return;
                foreach (var warning in ___failureIndicators)
                {
                    if (!warning || (warning.name != "ENGINE 02 FIRE" && warning.name != "ENGINE 05 FIRE")) continue;
                    warning.name = warning.name == "ENGINE 05 FIRE" ? "GE9X LEFT FIRE" : "GE9X RIGHT FIRE";
                    var caption = warning.GetComponentInChildren<Text>(true);
                    if (caption) caption.text = warning.name;
                }
            }
#endif
            private static void Postfix(StatusDisplay __instance,Aircraft __0)=>Apply(__instance,__0);
        }
    }
}
