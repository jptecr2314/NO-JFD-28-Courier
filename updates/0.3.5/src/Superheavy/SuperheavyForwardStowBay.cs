using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using UnityEngine;
using B=Japensou.NuclearOption.Superheavy.BomberFeedPlan.Box;
using P=Japensou.NuclearOption.Superheavy.BomberFeedPlan.Point;

namespace Japensou.NuclearOption.Superheavy
{
    // Read the serialized baked motion/mesh contract, never animate or rewrite
    // a shared prefab to measure it. No dependency on the optional data DLL.
    internal static class SuperheavyForwardStowBay
    {
        internal sealed class Measurement
        {
            internal BayDoor[] Gates;
            internal MeshFilter[] Meshes;
            internal B[] Closed,Open,Sweeps;
            internal B Mouth;
        }
        private static readonly ConditionalWeakTable<Aircraft,Measurement> Cache=new ConditionalWeakTable<Aircraft,Measurement>();
        internal static bool IsCurrent(Aircraft a)=>a&&a.definition?.jsonKey=="jp_bg280_bomber"&&
            a.GetComponents<Component>().Where(c=>c&&c.GetType().FullName=="Japensou.NuclearOption.AirframeData.BakedAirframe")
                .Any(c=>(c.GetType().GetField("MotionParts")?.GetValue(c) as Component[])?.Any(p=>p&&p.name.StartsWith("NATIVE_BayDoor_",StringComparison.Ordinal))==true);
        private static T Read<T>(Component data,string name)=>(T)(data.GetType().GetField(name)?.GetValue(data)
            ??throw new InvalidOperationException("Baked bay field missing: "+name));
        internal static Measurement Get(Aircraft aircraft)
        {
            if(!IsCurrent(aircraft))return null;
            return Cache.GetValue(aircraft,Measure);
        }
        private static B BoundsOf(Mesh mesh,Matrix4x4 matrix)
        {
            if(!mesh||!mesh.isReadable||mesh.vertexCount==0)throw new InvalidOperationException("Current door authored CPU mesh unavailable");
            var vertices=mesh.vertices;var first=matrix.MultiplyPoint3x4(vertices[0]);var bounds=new Bounds(first,Vector3.zero);
            foreach(var vertex in vertices)bounds.Encapsulate(matrix.MultiplyPoint3x4(vertex));
            var lo=bounds.min;var hi=bounds.max;
            if(hi.x<=lo.x||hi.y<=lo.y||hi.z<=lo.z)throw new InvalidOperationException("Current door has no complete physical volume");
            return new B(new P(lo.x,lo.y,lo.z),new P(hi.x,hi.y,hi.z));
        }
        private static Measurement Measure(Aircraft aircraft)
        {
            var data=aircraft.GetComponents<Component>().FirstOrDefault(c=>c&&c.GetType().FullName=="Japensou.NuclearOption.AirframeData.BakedAirframe");
            if(!data)throw new InvalidOperationException("Baked forward-stow motion contract missing");
            var motionParts=Read<Component[]>(data,"MotionParts");var kinds=Read<string[]>(data,"MotionKinds");
            var gates=Read<Component[]>(data,"MotionGates");var references=Read<Transform[]>(data,"MotionReferences");
            var rest=Read<Matrix4x4[]>(data,"MotionRestBodies");var travel=Read<Vector3[]>(data,"MotionTravel");
            var parts=Read<Component[]>(data,"PartObjects");var ids=Read<string[]>(data,"PartIds");
            var filters=Read<MeshFilter[]>(data,"SurfaceFilters");var owners=Read<string[]>(data,"SurfaceParts");
            var originals=Read<Mesh[]>(data,"SurfaceOriginals");
            var indices=Enumerable.Range(0,motionParts.Length).Where(i=>motionParts[i]&&kinds[i]=="bay"&&
                motionParts[i].name.StartsWith("NATIVE_BayDoor_",StringComparison.Ordinal)).ToArray();
            if(indices.Length!=8)throw new InvalidOperationException("Expected all eight authored forward-stow panels; got "+indices.Length);
            var closed=new List<B>();var open=new List<B>();var sweeps=new List<B>();var meshes=new List<MeshFilter>();var nativeGates=new List<BayDoor>();
            foreach(int i in indices)
            {
                var part=motionParts[i];var gate=gates[i] as BayDoor;
                if(!gate||!references[i])throw new InvalidOperationException("Forward-stow panel has no native gate/reference");
                nativeGates.Add(gate);int partIndex=Array.IndexOf(parts,part);
                if(partIndex<0)throw new InvalidOperationException("Forward-stow panel ownership missing");
                var rows=Enumerable.Range(0,filters.Length).Where(n=>owners[n]==ids[partIndex]&&filters[n]&&originals[n]&&originals[n].vertexCount>0).ToArray();
                if(rows.Length==0)throw new InvalidOperationException("No complete authored surfaces for "+ids[partIndex]);
                foreach(int n in rows)
                {
                    var filter=filters[n];meshes.Add(filter);
                    var toPart=part.transform.worldToLocalMatrix*filter.transform.localToWorldMatrix;
                    var toRoot=aircraft.transform.worldToLocalMatrix*references[i].localToWorldMatrix;
                    B previous=default;
                    // Identical monotone lift/slide law to NativePartitionActuator.
                    // Each interval reserves the union, not just its endpoints.
                    for(int step=0;step<=100;step++)
                    {
                        float phase=step/100f;
                        float lift=Mathf.SmoothStep(0,1,Mathf.Clamp01(phase/.16f));
                        float slide=Mathf.SmoothStep(0,1,Mathf.Clamp01((phase-.16f)/.84f));
                        var pose=toRoot*Matrix4x4.Translate(new Vector3(0,travel[i].y*lift,travel[i].z*slide))*rest[i]*toPart;
                        var box=BoundsOf(originals[n],pose);
                        if(step==0)closed.Add(box);else sweeps.Add(SuperheavySpatialWeaponsPlan.Union(new[]{previous,box}));
                        if(step==100)open.Add(box);previous=box;
                    }
                }
            }
            var result=new Measurement{Gates=nativeGates.Distinct().ToArray(),Meshes=meshes.Distinct().ToArray(),Closed=closed.ToArray(),Open=open.ToArray(),Sweeps=sweeps.ToArray()};
            result.Mouth=SuperheavySpatialWeaponsPlan.Union(result.Closed);
            Debug.Log("BG forward-stow measured: panels="+indices.Length+", gates="+result.Gates.Length+", surfaces="+result.Meshes.Length+", swept intervals="+result.Sweeps.Length+
                ", mouth x="+result.Mouth.Min.X+".."+result.Mouth.Max.X+", z="+result.Mouth.Min.Z+".."+result.Mouth.Max.Z);
            return result;
        }
        internal static void Apply(WeaponPlanGeometry geometry,Measurement measured)
        {
            var mouth=measured.Mouth;
            geometry.ExitZones=new[]{new WeaponExitZone(1,mouth.Min.X,mouth.Max.X,mouth.Min.Z,mouth.Max.Z)};
            geometry.DoorSweeps=measured.Sweeps;geometry.OpenDoorObstacles=measured.Open;
            geometry.DoorSweepMeasured=measured.Gates.Length>0&&measured.Closed.Length==measured.Open.Length&&measured.Sweeps.Length==measured.Closed.Length*100;
            geometry.DirectDropOnly=true;
            // The current bay is below the cabin deck. Ray parity against the
            // complete outer aircraft counts that deck AND the upper fuselage
            // and incorrectly calls the empty bay exterior. Its measured local
            // enclosure (including curved walls/ceiling) is the containment skin.
            // Collision and route tests still use every measured chamber wall.
            geometry.ContainmentWalls=geometry.Walls;
            geometry.OuterClearY=Math.Min(geometry.OuterClearY,mouth.Min.Y-.05f);
        }
    }
}
