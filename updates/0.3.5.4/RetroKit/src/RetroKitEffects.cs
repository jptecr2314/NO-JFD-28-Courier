using System;
using System.Collections.Generic;
using UnityEngine;

namespace Japensou.NuclearOption.Type12Retro
{
    // Created only on a released frame. Cargo preview templates stay silent
    // and never instantiate particle systems or start native rocket audio.
    internal sealed class RetroKitEffects : MonoBehaviour
    {
        private sealed class Outlet
        {
            internal RetroKitJet Jet;
            internal ParticleSystem Flame;
            internal ParticleSystem.MinMaxCurve Speed, Lifetime, Width, Emission;
            internal Light[] Lights;
            internal bool Burning;
        }
        private readonly List<Outlet> outlets=new List<Outlet>();
        private List<RetroKitJet> jets;
        private RetroKitAudio sound;
        private bool initialized;
        private bool stale;
        private float lastStep;
        private static bool reportedFailure,reportedMissing;

        internal static void Apply(RetroKitModelTag tag,float age)
        {
            if(tag==null||age<0f)return;
            RetroKitEffects effects=null;
            try
            {
                effects=tag.GetComponent<RetroKitEffects>();
                if(effects==null)effects=tag.gameObject.AddComponent<RetroKitEffects>();
                if(!effects.enabled)return;
                if(!effects.initialized)effects.Initialize(tag);
                effects.Step(age);
            }
            catch(Exception error)
            {
                // An unavailable/changed native effect cannot hide the working
                // frame, stop registration, or interrupt the physical descent.
                if(effects!=null)
                {
                    try{effects.StopEffects();}catch(Exception){ }
                    effects.enabled=false;
                }
                if(!reportedFailure)
                {
                    reportedFailure=true;
                    Type12RetroKitPlugin.Report("Native retro effects unavailable; frame and physics remain enabled: "+error.Message);
                }
            }
        }

        private static ParticleSystem Donor(string key)
        {
            UnitDefinition definition;
            if(Encyclopedia.Lookup==null||!Encyclopedia.Lookup.TryGetValue(key,out definition)||
                definition==null||definition.unitPrefab==null)return null;
            var fire=definition.unitPrefab.transform.Find("FireParticles");
            if(fire==null||fire.childCount!=0)return null;
            // Instantiate(Component) also clones its GameObject. Validate that
            // the selected child contains only the known rendering components.
            foreach(var component in fire.GetComponents<Component>())
            {
                if(component==null)return null;
                if(component is Transform||component is ParticleSystem||component is ParticleSystemRenderer||component is Light)continue;
                if(component.GetType().FullName=="UnityEngine.Rendering.Universal.UniversalAdditionalLightData")continue;
                return null;
            }
            return fire.GetComponent<ParticleSystem>();
        }

        private void Initialize(RetroKitModelTag tag)
        {
            initialized=true;
            jets=tag.Jets;
            var mainDonor=Donor("Rocket2");
            var rcsDonor=Donor("Rocket1")??mainDonor;
            var nativeRenderers=new List<Renderer>();
            foreach(var jet in tag.Jets)
            {
                var donor=jet.Main?mainDonor:rcsDonor;
                if(donor==null)continue;
                // Inactive during cloning/configuration: no play-on-awake flash
                // in the bay, no looping audio from the missile's parent.
                var holder=new GameObject("Native rocket exhaust");
                holder.SetActive(false);holder.transform.SetParent(jet.Socket,false);
                holder.transform.localRotation=Quaternion.FromToRotation(Vector3.forward,-jet.ForceAxis);
                var flameObject=UnityEngine.Object.Instantiate(donor.gameObject,holder.transform,false);
                flameObject.name=jet.Main?"Rocket2 native flame":"Rocket1 native RCS flame";
                flameObject.transform.localPosition=Vector3.zero;
                // Native Rocket2 offsets/rotates FireParticles for its tail.
                // Here the holder already points local +Z out of this nozzle.
                flameObject.transform.localRotation=Quaternion.identity;
                flameObject.transform.localScale=Vector3.one;
                flameObject.SetActive(true);
                var flame=flameObject.GetComponent<ParticleSystem>();
                flame.Stop(true,ParticleSystemStopBehavior.StopEmittingAndClear);
                var main=flame.main;
                var outlet=new Outlet {Jet=jet,Flame=flame,Speed=main.startSpeed,
                    Lifetime=main.startLifetime,Width=main.startSize,Emission=flame.emission.rateOverTime,
                    Lights=flameObject.GetComponentsInChildren<Light>(true)};
                main.playOnAwake=false;main.loop=true;main.startDelay=0f;
                main.stopAction=ParticleSystemStopAction.None;
                main.simulationSpace=ParticleSystemSimulationSpace.Local;
                main.customSimulationSpace=null;main.useUnscaledTime=false;
                main.maxParticles=jet.Main?160:64;
                var emission=flame.emission;emission.rateOverTime=0f;emission.rateOverDistance=0f;
                emission.SetBursts(new ParticleSystem.Burst[0]);
                foreach(var light in outlet.Lights)
                {
                    light.enabled=false;light.intensity=0f;light.range=6f;
                    light.shadows=LightShadows.None;
                }
                // Keep the native flame shader, texture, stretched-billboard
                // renderer and color/size-over-lifetime curves unchanged.
                nativeRenderers.AddRange(flameObject.GetComponentsInChildren<Renderer>(true));
                outlets.Add(outlet);holder.SetActive(true);
            }
            var lod=tag.GetComponent<LODGroup>();
            if(lod!=null&&nativeRenderers.Count>0)
            {
                var levels=lod.GetLODs();
                if(levels.Length>0)
                {
                    var all=new List<Renderer>(levels[0].renderers);all.AddRange(nativeRenderers);
                    levels[0].renderers=all.ToArray();lod.SetLODs(levels);
                    lod.localReferencePoint=new Vector3(0f,-3f,0f);lod.size=24f;
                }
            }
            sound=RetroKitAudio.Create(transform);
            if(outlets.Count==0&&!reportedMissing)
            {
                reportedMissing=true;
                Type12RetroKitPlugin.Report("Native Rocket2/FireParticles donor missing or changed; retaining the frame's fallback exhaust.");
            }
            Type12RetroKitPlugin.Report("Native retro effects ready: Rocket2="+(mainDonor!=null)+
                ", Rocket1="+(rcsDonor!=null)+", outlets="+outlets.Count+", audio="+(sound!=null)+
                "; fire length, width, emission and sound follow thrust.");
        }

        private static ParticleSystem.MinMaxCurve Scaled(ParticleSystem.MinMaxCurve value,float multiplier)
        {
            if(value.mode==ParticleSystemCurveMode.Constant)value.constant*=multiplier;
            else if(value.mode==ParticleSystemCurveMode.TwoConstants)
            {value.constantMin*=multiplier;value.constantMax*=multiplier;}
            else value.curveMultiplier*=multiplier;
            return value;
        }

        private void Step(float age)
        {
            lastStep=Time.time;stale=false;
            float soundPower=0f;
            // Native sound remains independent of an unavailable/rejected flame
            // donor; fallback lines still represent these motor commands.
            foreach(var jet in jets)
                soundPower=Mathf.Max(soundPower,RetroEffectEnvelope.Sample(
                    age>=RetroDescentLaw.SeparationDelay?jet.Power:0f,jet.Main).Sound);
            foreach(var outlet in outlets)
            {
                var sample=RetroEffectEnvelope.Sample(age>=RetroDescentLaw.SeparationDelay?outlet.Jet.Power:0f,outlet.Jet.Main);
                // The fallback line is used only if this native outlet failed
                // to initialize. Never draw both flames over the same nozzle.
                outlet.Jet.Core.enabled=false;outlet.Jet.Halo.enabled=false;
                bool burning=sample.Power>0f;
                var main=outlet.Flame.main;
                main.startSpeed=Scaled(outlet.Speed,sample.Speed);
                main.startLifetime=Scaled(outlet.Lifetime,sample.Lifetime);
                main.startSize=Scaled(outlet.Width,sample.Width);
                var emission=outlet.Flame.emission;
                emission.rateOverTime=Scaled(outlet.Emission,sample.Emission);
                if(burning&&!outlet.Burning)outlet.Flame.Play(true);
                else if(!burning&&outlet.Burning)outlet.Flame.Stop(true,ParticleSystemStopBehavior.StopEmitting);
                outlet.Burning=burning;
                foreach(var light in outlet.Lights)
                {
                    light.enabled=outlet.Jet.Main&&burning;
                    light.intensity=outlet.Jet.Main?5f*sample.Power:0f;
                }
            }
            if(sound!=null)sound.SetPower(soundPower);
        }

        private void StopEffects()
        {
            foreach(var outlet in outlets)
            {
                if(outlet.Flame!=null)outlet.Flame.Stop(true,ParticleSystemStopBehavior.StopEmittingAndClear);
                if(outlet.Lights!=null)foreach(var light in outlet.Lights)if(light!=null)light.enabled=false;
                outlet.Burning=false;
            }
            if(sound!=null)sound.Silence();
        }
        private void Update()
        {
            // A disabled/destroyed vehicle controller can stop issuing thrust
            // while the cosmetic root remains active on the wreck.
            if(initialized&&!stale&&Time.time-lastStep>0.35f)
            {stale=true;StopEffects();}
        }
        private void OnDisable(){StopEffects();}
        private void OnDestroy(){StopEffects();}
    }
}
