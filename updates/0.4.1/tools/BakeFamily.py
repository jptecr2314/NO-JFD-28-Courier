"""Rebuild Blueprinter assets and view-dependent mesh buffers from the public 0.3.5.3 model.
Run under CPython 3.12 with UnityPy, numpy, meshoptimizer==0.2.30a0. Never edits the input.
"""
from pathlib import Path
import sys, json, hashlib, struct, collections, gzip
import numpy as np
import UnityPy
import meshoptimizer as mo

source, dest = map(Path, sys.argv[1:3])
if hashlib.file_digest(source.open('rb'), 'sha256').hexdigest() != '9ecfb76bfd7fdc909ee23c11bbaa7aed1f298b8b962c32c22d4a0947b64eace6':
    raise ValueError('Requires unchanged 0.3.5.3 blueprint')
dest.mkdir(exist_ok=True, parents=True)
bundle = dest / source.name
assert source.resolve() != bundle.resolve()
env = UnityPy.load(str(source))
objects = {x.path_id:x for x in env.objects}
bg = objects[6827319406949883629].read()
assert bg.m_Name=='Bastion'
root = bg.m_Component[0].component.read()
drop = set()
keep = []
for ref in root.m_Children:
    tr = ref.read()
    go = tr.m_GameObject.read()
    if not go.m_Name.startswith(('SHGT_ArmamentDoorSweep_', 'SHGT_ArmamentDoorOpen_')):
        keep.append(ref)
        continue
    assert not tr.m_Children and len(go.m_Component)==1 and go.m_Component[0].component.path_id==ref.path_id
    drop.update((ref.path_id,tr.m_GameObject.path_id))
assert len(drop)==6464
root.m_Children = keep
root.save()
manifest=0
for reader in objects.values():
    if reader.type.name=='TextAsset' and b'patch_manifest' in reader.get_raw_data()[:32]:
        item=reader.read()
        assert 'SHGT_ArmamentDoor' not in item.m_Script
        payload=json.loads(item.m_Script)
        payload['modVersion']='0.4.0'
        item.m_Script=json.dumps(payload,ensure_ascii=False,separators=(',',':'))
        item.save()
        manifest+=1
    if reader.type.name=='AssetBundle':
        asset=reader.read()
        offsets=[0]
        live=[]
        for ref in asset.m_PreloadTable:
            if ref.file_id!=0 or ref.path_id not in drop: live.append(ref)
            offsets.append(len(live))
        for info in [asset.m_MainAsset]+[i for key,i in asset.m_Container]:
            assert info.asset.path_id not in drop
            i=info.preloadIndex
            info.preloadSize=offsets[i+info.preloadSize]-offsets[i]
            info.preloadIndex=offsets[i]
        asset.m_PreloadTable=live
        asset.save()
assert manifest==1
# The two marker classes are empty leaf transforms. Fail on any other local PPtr.
for ident,reader in objects.items():
    if ident in drop or reader.type.name in ('Mesh','Texture2D','AudioClip'):continue
    raw=reader.get_raw_data()
    if reader.data is not None: raw=reader.data
    if len(raw)>=12:
        for offset in [0,4]:
            if len(raw)<offset+8:continue
            hits=drop.intersection(np.frombuffer(raw,'<i8',offset=offset,count=(len(raw)-offset)//8).tolist())
            if hits: raise RuntimeError((reader.type.name,ident,hits.pop()))
for ident in drop:del objects[ident].assets_file.objects[ident]
output=env.file.save(packer='lz4')
if bundle.exists():
    assert hashlib.file_digest(bundle.open('rb'),'sha256').digest()==hashlib.sha256(output).digest()
else:
    bundle.write_bytes(output)
del output
# Re-open the actual player data, not the reader's original, cached source bytes.
env=UnityPy.load(str(bundle))
objects={x.path_id:x for x in env.objects}
assert not drop.intersection(objects)
root=objects[6827319406949883629].read().m_Component[0].component.read()
assert len(root.m_Children)==len(keep)
print('Bastion removed marker pairs',len(drop)//2,'root children',len(keep),flush=True)

# Mesh topology is never used as a substitute for the original damage or collision geometry.
# Copy vertex records verbatim, preserving UV sets, paint, normals and tangent handedness.
def bake(m):
    vd=m.m_VertexData
    count=vd.m_VertexCount
    channels=[(i,c.format,c.dimension) for i,c in enumerate(vd.m_Channels) if c.dimension]
    sizes=[]
    for c in vd.m_Channels:
        if not c.dimension: continue
        if c.format not in (0,2) or c.stream!=0 or c.offset!=sum(sizes):return
        sizes.append(c.dimension*(4 if c.format==0 else 1))
    stride=sum(sizes)
    if not channels or channels[0]!=(0,0,3) or m.m_MeshCompression or count*stride!=len(vd.m_DataSize):return
    if any(s.topology!=0 or s.indexCount%3 for s in m.m_SubMeshes):return
    vertices=np.frombuffer(vd.m_DataSize,np.uint8).reshape(count,stride)
    positions=np.ascontiguousarray(vertices[:,:12].view('<f4'))
    if not np.isfinite(positions).all():return
    dtype=np.dtype('<u4' if m.m_IndexFormat else '<u2')
    ib=bytes(m.m_IndexBuffer)
    parts=[np.frombuffer(ib,dtype,count=s.indexCount,offset=s.firstByte).astype(np.uint32)+s.baseVertex for s in m.m_SubMeshes]
    assert all(not len(p) or int(p.max())<count for p in parts)
    total=sum(map(len,parts))
    if total<360:return
    levels=[]
    hardEdges=m.m_Name.startswith(('Surface_', 'Courier visual LOD','Seam_','BombBay_','Paint_','Root_'))
    cabin=m.m_Name in ('MilitaryCockpit','SHGT_CrewCompartments_SurfacePolicy')
    if m.m_Name.startswith('Cabin_NATIVE_LocalFrame_'):return
    for fraction,tolerance in ((.42,.006),(.115,.025)):
        indices=[]
        for p in parts:
            # Never collapse across submeshes. Keep shell boundaries watertight.
            reduced=np.empty_like(p)
            n=mo.simplify(reduced,p,positions,target_index_count=3*max(4,int(len(p)*fraction/3)),
                          target_error=tolerance,options=mo.SIMPLIFY_LOCK_BORDER if hardEdges else 0) if len(p)>72 else 0
            if cabin and len(p)>120:
                # A closed cockpit seen through the windows. Retain larger structures by material,
                # eliminate small instrument relief at distance only. Never used for a HUD or collision.
                used,inv=np.unique(p,return_inverse=True)
                local=positions[used].copy()
                target=int(len(p)*(.107 if fraction>.2 else .027)/3)*3
                sloppy=np.empty_like(p)
                size=mo.simplify_sloppy(sloppy,inv.astype(np.uint32).ravel(),local,
                          target_index_count=max(target,18),target_error=.05 if fraction>.2 else .10)
                if size>=12 and size<n:
                    reduced[:size]=used[sloppy[:size]]
                    n=size
            if n>=12:assert n%3==0 and np.isin(reduced[:n],p).all(),m.m_Name
            indices.append(reduced[:n] if n>=12 else p)
        allidx=np.concatenate(indices)
        if len(allidx)>=total*.9:
            levels.append((0,b''));continue
        used,compact=np.unique(allidx,return_inverse=True)
        data=bytearray(struct.pack('<ii',len(used),len(channels)))
        for c in channels:data.extend(bytes(c))
        data.extend(struct.pack('<i',stride))
        data.extend(vertices[used].tobytes())
        data.extend(struct.pack('<'+'i'*len(indices),*map(len,indices)))
        data.extend(compact.astype('<u4' if len(used)>65535 else '<u2').tobytes())
        levels.append((len(allidx),bytes(data)))
    if levels[1][0]==0 and levels[0][0]==0:return
    return (m.m_Name,count,len(parts),total), levels

def gather(obj,targets):
    for r in obj.m_Component:
        c=objects[r.component.path_id]
        if c.type.name=='MeshFilter':
            p=c.read().m_Mesh
            if p.path_id and not p.file_id:targets[p.path_id]+=1
        if c.type.name in ('Transform','RectTransform'):
            for child in c.read().m_Children:gather(child.read().m_GameObject.read(),targets)
counts={}
for ident in (-2639416873397742827,6827319406949883629):
    obj=objects[ident].read()
    targets=counts[obj.m_Name]=collections.Counter()
    gather(obj,targets)
# Paint-specific UVs are bound to BakedAirframe and CourierPresentationData separately.
# Scan aligned file-local object references, never guess a paint layout from the mesh name.
additional=set()
for ident in (-2639416873397742827,6827319406949883629):
    for ref in objects[ident].read().m_Component:
        c=objects[ref.component.path_id]
        if c.type.name!='MonoBehaviour':continue
        try:script=c.read(check_read=False).m_Script.read().m_ClassName
        except Exception:continue
        if script not in ('BakedAirframe','CourierPresentationData'):continue
        raw=c.get_raw_data()
        for at in range(32,len(raw)-11,4):
            fid,pid=struct.unpack_from('<iq',raw,at)
            if not fid and pid in objects and objects[pid].type.name=='Mesh':
                additional.add(pid)
maps={}; entries={};conflicts=set()
for ident in sorted(additional.union(*(set(t) for t in counts.values()))):
    m=objects[ident].read()
    out=bake(m)
    if not out:continue
    key,levels=out
    if key in entries and entries[key]!=levels:conflicts.add(key)
    entries[key]=levels
    maps[ident]=key
for key in conflicts:del entries[key]
for name,targets in counts.items():
    sums=np.zeros(3,dtype=np.int64)
    for ident,n in targets.items():
        key=maps.get(ident)
        if key in entries:sums+=n*np.array([key[3]]+[i or key[3] for i,b in entries[key]])//3
    print(name,'eligible instance triangles, including hidden',sums,flush=True)
with (dest/'FamilyLod.dat').open('wb') as f:
    f.write(struct.pack('<ii',0x40464c44,len(entries)))
    for (name,nv,nsub,ni),levels in sorted(entries.items()):
        encoded=name.encode('utf8')
        f.write(struct.pack('<iiii',len(encoded),nv,nsub,ni))
        f.write(encoded)
        for n,data in levels:
            compressed=gzip.compress(data,compresslevel=2,mtime=0) if n else b''
            f.write(struct.pack('<ii',n,len(compressed)))
            f.write(compressed)
print('LODs',len(entries),'ambiguous keys skipped',len(conflicts))
