"""Stage the local 0.4.1 candidate and verify all bytes by re-extraction."""
import hashlib,json,sys,zipfile,shutil
from pathlib import Path

source=Path(__file__).resolve().parents[1]
build,baked,output,stage=map(Path,sys.argv[1:])
plugin='br.japensou.nuclearoption.superheavygroundtest'
prefix='BepInEx/plugins/'+plugin+'/'
version='0.4.1'
name='JFD-28-Courier-'+version+'-Balanced-JFD-BG.zip'
def digest(path):
    with path.open('rb') as f:return hashlib.file_digest(f,'sha256').hexdigest().upper()
def save(path,data):
    path.write_text(json.dumps(data,indent=2,ensure_ascii=False)+'\n',encoding='utf-8')
for d in (output,stage): d.mkdir(exist_ok=False,parents=True)
manifest=json.loads((source/'VALIDATION.json').read_text(encoding='utf-8-sig'))
assert digest(build/'Type12RetroKit.dll')==manifest['embeddedRetroKit']['sha256']
assert digest(build/'SuperheavyAirframeData.dll')==manifest['requiredAssets'][1]['sha256']
assert digest(source/'FamilyLod.dat')==digest(baked/'FamilyLod.dat')
files={x.name:x for x in build.glob('*.dll')}
files.update({x.name:x for x in baked.glob('*.nobp')})
assert len(files)==5
for item in manifest['files']+manifest['requiredAssets']:
    item['sha256']=digest(files[item['name']])
manifest['aircraft']=['jp_superheavy_ground_test','jp_bg280_bomber']
manifest.update(version=version,gameVersion=manifest['gameVersion'],familyRuntimeBuildVersion=version,renderTableSha256=digest(source/'FamilyLod.dat'),validation=dict(channel='local',mode='single-player',inGameCandidate=version,notes='Offline review build. Keep the previous release for rollback. Test reports are distributed separately.'))
save(source/'VALIDATION.json',manifest)
save(source/'meta.json',dict(id=plugin,artifact=dict(fileName=name,version=version,category='preRelease',type='plugin',gameVersion=manifest['gameVersion'],dependencies=[dict(version='2.2.1',id='com.nikkorap.blueprinter')])))
for leaf in ('meta.json','VALIDATION.json','RELEASE_NOTES.md','THIRD_PARTY_NOTICES.md','GROUND_UNITS_CARGO.md'): files[leaf]=source/leaf
def write(z,file,key):
    if file.is_symlink() or file.name.startswith('.') or '..' in Path(key).parts:raise ValueError(key)
    entry=zipfile.ZipInfo(key,(2026,1,1,0,0,0))
    if file.suffix not in ('.dat','.png'):
        entry.compress_type=zipfile.ZIP_DEFLATED
        entry._compresslevel=6 if file.suffix=='.nobp' else 2
    with z.open(entry,'w') as dest,file.open('rb') as src:shutil.copyfileobj(src,dest,1024*1024)
with zipfile.ZipFile(output/name,'x') as z:
    for key,file in sorted(files.items()):write(z,file,prefix+key)
with zipfile.ZipFile(output/name) as z:
    assert sorted(z.namelist())==sorted(prefix+k for k in files)
    for k,file in files.items():
        with z.open(prefix+k) as data,(stage/k).open('xb') as dest:shutil.copyfileobj(data,dest,1024*1024)
        assert digest(stage/k)==digest(file)
srcname='JFD-28-Courier-'+version+'-JFD-BG-runtime-source.zip'
with zipfile.ZipFile(output/srcname,'x') as z:
    for file in sorted(source.rglob('*')):
        if not file.is_file():continue
        key=file.relative_to(source).as_posix()
        if key.startswith(('src/Aac29/', 'aac29-')) or file.name.startswith('JP_AAC29.'): continue
        if key in ('src/Superheavy/assets/wing-liners/mesh.dat','src/Superheavy/assets/fuselage-panels/mesh.dat'): continue
        if key.endswith(('.pyc','.log','.zip','.dll','.exe','.pdb')):raise ValueError(key)
        write(z,file,key)
with zipfile.ZipFile(output/srcname) as z:assert z.testzip() is None
record={k:digest(output/k) for k in (name,srcname)}
save(output/'checksums.json',dict(archives=record,contents={k:digest(f) for k,f in files.items()}))
print(record)
