using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Japensou.NuclearOption.CurrentDamage
{
    // Bastion keeps these animated renderers outside its fracture surfaces and
    // has no Courier detail-paint table. Preserve their authored UV charts and
    // use the selected, already-shipped atlas instead of a texture-less gray.
    internal sealed class BastionGearPaint:MonoBehaviour
    {
        private sealed class Chart
        {
            internal Mesh Original;internal readonly Mesh[] Layouts=new Mesh[3];internal int Users;
            internal Mesh Layout(int channel)
            {
                if(Layouts[channel])return Layouts[channel];
                var uv=new List<Vector2>();Original.GetUVs(channel,uv);
                if(uv.Count!=Original.vertexCount)throw new InvalidOperationException("Bastion gear paint UV channel missing: "+Original.name+" / "+channel);
                var baseUv=new List<Vector2>();Original.GetUVs(0,baseUv);
                if(baseUv.SequenceEqual(uv))return Layouts[channel]=Original;
                var copy=Instantiate(Original);copy.name=Original.name+" gear paint UV "+channel;copy.SetUVs(0,uv);copy.UploadMeshData(true);
                return Layouts[channel]=copy;
            }
        }
        private sealed class Entry {internal MeshFilter Filter;internal MeshRenderer Renderer;internal int[] Slots;internal Chart Chart;}
        private static readonly Dictionary<Mesh,Chart> Charts=new Dictionary<Mesh,Chart>();
        private readonly List<Entry> entries=new List<Entry>();private bool bound;
        internal int LastChannel {get;private set;}
        internal Mesh OriginalFor(MeshFilter filter)=>entries.FirstOrDefault(e=>e.Filter==filter)?.Chart.Original;
        internal void Apply(LiveryData livery,int channel)
        {
            if(!livery||!livery.Texture)return;
            if(channel<0||channel>2)throw new ArgumentOutOfRangeException(nameof(channel));
            var a=GetComponent<Aircraft>();if(a?.definition?.jsonKey!="jp_bg280_bomber")return;
            if(!bound)
            {
                foreach(var r in GetComponentsInChildren<MeshRenderer>(true).Concat(a.partLookup.OfType<AeroPart>().SelectMany(p=>p.GetComponentsInChildren<MeshRenderer>(true))).Distinct())
                {
                    if(!r||!r.name.StartsWith("SHGT_Gear",StringComparison.Ordinal)||r.GetComponent<NativePartitionSurface>())continue;
                    var f=r.GetComponent<MeshFilter>();if(!f||!f.sharedMesh)continue;
                    var slots=Enumerable.Range(0,r.sharedMaterials.Length).Where(i=>r.sharedMaterials[i]&&r.sharedMaterials[i].name=="SHGT_LiveryPaint").ToArray();
                    if(slots.Length==0)continue;
                    if(!Charts.TryGetValue(f.sharedMesh,out var chart)){chart=new Chart{Original=f.sharedMesh};chart.Layouts[0]=f.sharedMesh;Charts.Add(f.sharedMesh,chart);}
                    chart.Users++;entries.Add(new Entry{Filter=f,Renderer=r,Slots=slots,Chart=chart});
                }
                bound=true;
            }
            var layouts=entries.Select(e=>e.Chart.Layout(channel)).ToArray();var block=new MaterialPropertyBlock();
            for(int i=0;i<entries.Count;i++)
            {
                var e=entries[i];if(!e.Filter||!e.Renderer)continue;e.Filter.sharedMesh=layouts[i];
                foreach(int slot in e.Slots)
                {block.Clear();e.Renderer.GetPropertyBlock(block,slot);block.SetTexture("_BaseMap",livery.Texture);block.SetColor("_BaseColor",Color.white);block.SetFloat("_Smoothness",livery.Glossiness);e.Renderer.SetPropertyBlock(block,slot);}
            }
            LastChannel=channel;
        }
        private void OnDestroy()
        {
            foreach(var e in entries)if(--e.Chart.Users==0)
            {
                foreach(var mesh in e.Chart.Layouts.Where(m=>m&&m!=e.Chart.Original).Distinct())Destroy(mesh);
                Charts.Remove(e.Chart.Original);
            }
        }
    }
}
