"""Migrate Blueprinter manifest and serialized script references without changing meshes."""
import json,sys,pathlib,UnityPy
src,dest=map(pathlib.Path,sys.argv[1:3])
if dest.exists(): raise FileExistsError(dest)
e=UnityPy.load(str(src))
manifest=script=0
for o in e.objects:
 if o.type.name=='TextAsset' and b'patch_manifest' in o.get_raw_data()[:32]:
  a=o.read()
  old=a.m_Script
  s=old.replace('UnityEngine.PhysicMaterial, UnityEngine.PhysicsModule','UnityEngine.PhysicsMaterial, UnityEngine.PhysicsModule').replace('MountedCargo, Assembly-CSharp','MountedCargo, Type12RetroKit')
  for k,v in [('groundHit_20mm','cannonHit_20mm_dirt'),('cannonHit_50mm_dusty','cannonHit_50mm_dirt'),('ShellSplash_1kg','cannonHit_50mm_water'),('radarblip1','radarblip_detected'),('radarWarningExisting','radarWarningDetected'),('engineglow_blue','softGlow')]:
   s=s.replace('"'+k+'"','"'+v+'"')

  j=json.loads(s)
  # New game no longer has these mounted prefabs. The Courier now uses native UnitCargo.
  replaced=set('6x6_1_APCx1 6x6_1_IFVx1 6x6_1_ATx1 6x6_1_AAx1 FuelContainer1x1 MunitionsSmallPallet2x1 MunitionsContainerx1 NavalSupplyContainerx1 RadarContainerx1 SAMTurret1x1 CargoUnload'.split())
  records=j['Patches']
  j['Patches']=[r for r in records if r['GameAsset']['id'].split('|')[0] not in replaced]
  assert len(records)-len(j['Patches'])==11
  assert j['schemaVersion']==3
  if len(sys.argv)>3: j['modVersion']=sys.argv[3]
  j['gameVersion']='0.35'
  a.m_Script=json.dumps(j,ensure_ascii=False,separators=(',',':'))
  a.save()
  manifest+=1
  print(src.name,old.count('UnityEngine.PhysicMaterial,'),old.count('MountedCargo, Assembly-CSharp'))
 if o.type.name=='MonoScript' and b'MountedCargo' in o.get_raw_data():
  a=o.read()
  if a.m_ClassName=='MountedCargo' and a.m_AssemblyName=='Assembly-CSharp.dll':
   a.m_AssemblyName='Type12RetroKit.dll'
   a.save()
   script+=1
assert manifest==1
print('scripts',script)
dest.write_bytes(e.file.save(packer='lz4'))


