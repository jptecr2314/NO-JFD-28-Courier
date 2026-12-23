using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering;
using Clock = System.Diagnostics.Stopwatch;

namespace Japensou.NuclearOption.CurrentDamage
{
    // One table per installation. Only MeshFilters on the simulated family are touched.
    // Full meshes stay assigned to the collider, paint source, bay planner and wound solver.
    internal sealed class FamilyView
    {
        sealed class Buffer
        {
            public long Offset;
            public int Bytes;
            public int IndexCount;
            public Bounds AuthoredBounds;
            public Mesh Mesh;
            public Task<byte[]> Pending;
            public bool Invalid;
        }
        sealed class Entry { public Buffer Mid, Far; }
        sealed class Slot
        {
            public MeshFilter Filter;
            public Renderer Renderer;
            public Mesh Source,Shown;
            public Entry Entry;
        }
        static readonly Dictionary<(string,int,int,int),Entry> catalog=new Dictionary<(string,int,int,int),Entry>();
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Mesh,Entry> known=new System.Runtime.CompilerServices.ConditionalWeakTable<Mesh,Entry>();
        static readonly Queue<Buffer> jobs=new Queue<Buffer>();
        static int frame=-1;
        static bool loaded;
        readonly Slot[] slots;
        readonly Transform root;
        int level, cursor;
        float nextCheck;
        internal int Level=>level;
        internal int Count=>slots.Length;

        internal static void Initialize()
        {
            if(loaded)return;
            using(var stream=typeof(FamilyView).Assembly.GetManifestResourceStream("Courier.FamilyLod"))
            using(var r=new BinaryReader(stream))
            {
                if(r.ReadInt32()!=0x40464c44)throw new InvalidDataException("Family view table");
                int count=r.ReadInt32();
                for(int i=0;i<count;i++)
                {
                    int len=r.ReadInt32(),v=r.ReadInt32(),s=r.ReadInt32(),n=r.ReadInt32();
                    string name=Encoding.UTF8.GetString(r.ReadBytes(len));
                    Buffer Read()
                    {
                        int size=r.ReadInt32(),bytes=r.ReadInt32();
                        long offset=stream.Position;
                        if(bytes<0 || offset+bytes>stream.Length)throw new InvalidDataException("Bad render buffer");
                        stream.Position+=bytes;
                        return size==0?null:new Buffer{Offset=offset,Bytes=bytes,IndexCount=size};
                    }
                    catalog.Add((name,v,s,n),new Entry{Mid=Read(),Far=Read()});
                }
            }
            loaded=true;
            CurrentAirframeDamagePlugin.Log.LogInfo("Family 0.4.0 baked render meshes: "+catalog.Count);
        }

        // Keep a render substitution out of measurements even on a cold catalog lookup.
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<MeshFilter,Slot> owners=new System.Runtime.CompilerServices.ConditionalWeakTable<MeshFilter,Slot>();
        internal static Mesh Authored(MeshFilter filter)
        {
            return filter && owners.TryGetValue(filter,out var row) && row.Shown &&
                row.Shown==filter.sharedMesh && row.Source ? row.Source : null;
        }

        static Entry Find(Mesh mesh)
        {
            if(!mesh||mesh.vertexCount<30)return null;
            if(known.TryGetValue(mesh,out var found))return found;
            int total=0;
            for(int i=0;i<mesh.subMeshCount;i++)total+=(int)mesh.GetIndexCount(i);
            if(!catalog.TryGetValue((mesh.name,mesh.vertexCount,mesh.subMeshCount,total),out found))return null;
            known.Add(mesh,found);
            return found;
        }
        public FamilyView(Transform root,Renderer[] renderers)
        {
            this.root=root;
            var list=new List<Slot>();
            foreach(var renderer in renderers)
            {
                if(!(renderer is MeshRenderer)||!renderer.TryGetComponent<MeshFilter>(out var f))continue;
                var mesh=f.sharedMesh;
                var entry=Find(mesh);
                if(entry==null)continue;
                var slot=new Slot{Filter=f,Renderer=renderer,Source=mesh,Entry=entry};
                owners.Remove(f);
                owners.Add(f,slot);
                list.Add(slot);
            }
            slots=list.ToArray();
        }

        static byte[] Inflate(Buffer buffer)
        {
            // Re-open the read-only embedded stream per worker. No copy of the entire
            // archive is retained in managed memory, and no Unity calls run on the worker.
            using(var data=typeof(FamilyView).Assembly.GetManifestResourceStream("Courier.FamilyLod"))
            {
                data.Position=buffer.Offset;
                var bytes=new BinaryReader(data).ReadBytes(buffer.Bytes);
                using(var input=new GZipStream(new MemoryStream(bytes,false),CompressionMode.Decompress))
                using(var output=new MemoryStream())
                {
                    input.CopyTo(output);
                    return output.ToArray();
                }
            }
        }
        static void Upload(Buffer buffer,byte[] payload)
        {
            using(var r=new BinaryReader(new MemoryStream(payload,false)))
            {
                int nv=r.ReadInt32();
                var attributes=new VertexAttributeDescriptor[r.ReadInt32()];
                for(int i=0;i<attributes.Length;i++)
                    attributes[i]=new VertexAttributeDescriptor((VertexAttribute)r.ReadByte(),(VertexAttributeFormat)r.ReadByte(),r.ReadByte());
                int stride=r.ReadInt32();
                int offset=(int)r.BaseStream.Position;
                r.BaseStream.Seek(stride*nv,SeekOrigin.Current);
                // The byte count of the raw index section follows from the total and index format.
                int bytes=buffer.IndexCount*(nv>65535?4:2);
                int sections=(payload.Length-bytes-(int)r.BaseStream.Position)/4;
                if(sections<1)throw new InvalidDataException("Missing render sections");
                var mesh=new Mesh{name="Family view"};
                try
                {
                    mesh.SetVertexBufferParams(nv,attributes);
                    if(mesh.GetVertexBufferStride(0)!=stride)throw new InvalidDataException("Invalid vertex stride");
                    mesh.SetVertexBufferData(payload,offset,0,nv*stride,0,MeshUpdateFlags.DontRecalculateBounds);
                    mesh.SetIndexBufferParams(buffer.IndexCount,nv>65535?IndexFormat.UInt32:IndexFormat.UInt16);
                    mesh.SetIndexBufferData(payload,payload.Length-bytes,0,bytes,MeshUpdateFlags.DontRecalculateBounds);
                    mesh.subMeshCount=sections;
                    int pos=0;
                    for(int i=0;i<sections;i++)
                    {
                        int length=r.ReadInt32();
                        mesh.SetSubMesh(i,new SubMeshDescriptor(pos,length,MeshTopology.Triangles));
                        pos+=length;
                    }
                    if(pos!=buffer.IndexCount)throw new InvalidDataException("Incomplete index buffer");
                    mesh.bounds=buffer.AuthoredBounds;
                    mesh.UploadMeshData(true);
                    buffer.Mesh=mesh;
                }
                catch { UnityEngine.Object.Destroy(mesh); throw; }
            }
        }

        // One queue for the whole scene. Never block a render thread on decompression.
        static void Pump()
        {
            if(frame==Time.frameCount||jobs.Count==0)return;
            frame=Time.frameCount;
            long start=Clock.GetTimestamp();
            while(jobs.Count>0 && jobs.Peek().Pending.IsCompleted)
            {
                var b=jobs.Dequeue();
                try{Upload(b,b.Pending.GetAwaiter().GetResult());}
                catch(Exception e)
                {
                    b.Invalid=true;
                    CurrentAirframeDamagePlugin.Log.LogError("Family view retained original mesh: "+e);
                }
                b.Pending=null;
                if((Clock.GetTimestamp()-start)*1000.0/Clock.Frequency>.32)break;
            }
        }

        public void Tick()
        {
            Pump();
            if(Time.unscaledTime>=nextCheck)
            {
                nextCheck=Time.unscaledTime+.10f;
                var camera=Camera.main;
                float d=0;
                if(camera)
                {
                    // Perspective equivalent at 60 degrees. Respect scoped views and orthographic zoom.
                    d=camera.orthographic?camera.orthographicSize*1.73205f:
                       Vector3.Distance(camera.transform.position,root.position)*Mathf.Tan(camera.fieldOfView*.5f*Mathf.Deg2Rad)*1.73205f;
                }
                int next=d>(level==2?485f:565f)?2:d>(level>0?135f:165f)?1:0;
                if(next!=level)
                {
                    level=next;cursor=0;
                    if(level==0){Restore();return;}
                }
            }
            if(level==0||slots.Length==0)return;
            // Check a portion of the aircraft each frame. A new paint or damage mesh always wins.
            for(int k=0;k<Math.Min(48,slots.Length);k++)
            {
                if(cursor==slots.Length)cursor=0;
                var row=slots[cursor++];
                if(!row.Filter||!row.Renderer||!row.Renderer.enabled||row.Renderer.forceRenderingOff||
                   !row.Renderer.gameObject.activeInHierarchy)continue;
                Mesh actual=row.Filter.sharedMesh;
                if(actual!=row.Source && actual!=row.Shown)
                {
                    row.Shown=null;
                    row.Source=actual;
                    row.Entry=Find(actual);
                }
                if(row.Entry==null||!actual)continue;
                var b=level==2?(row.Entry.Far??row.Entry.Mid):row.Entry.Mid;
                if(b==null||b.Invalid)
                {
                    if(row.Shown && actual==row.Shown)row.Filter.sharedMesh=row.Source;
                    row.Shown=null;
                    continue;
                }
                if(b.Mesh)
                {
                    if(actual!=b.Mesh)
                    {
                        if(row.Source.bounds!=b.AuthoredBounds)continue;
                        row.Filter.sharedMesh=b.Mesh;
                    }
                    row.Shown=b.Mesh;
                }
                else if(b.Pending==null && jobs.Count<12)
                {
                    b.AuthoredBounds=row.Source.bounds;
                    b.Pending=Task.Run(()=>Inflate(b));
                    jobs.Enqueue(b);
                }
            }
        }

        public void Restore()
        {
            foreach(var row in slots)
                if(row.Filter && row.Shown && row.Filter.sharedMesh==row.Shown && row.Source)
                    row.Filter.sharedMesh=row.Source;
            level=0;
        }
    }
}
