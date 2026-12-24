"""Check every distance buffer, including meshes that do not load with the default paint."""
import array, gzip, io, struct, sys
from pathlib import Path

def check(file):
    def ints(reader,n):
        return struct.unpack("<"+"i"*n,reader.read(n*4))
    def integer(reader):
        return ints(reader,1)[0]
    tables=[0,0]
    restored=[0,0]
    triangles=[0,0]
    keys=set()
    with file.open('rb') as stream:
        signature,count=ints(stream,2)
        assert signature==0x40464c44 and 0<count<100000
        for _ in range(count):
            length,vertices,parts,total=ints(stream,4)
            assert 0<=length<65536 and vertices>0 and 0<parts<1024 and total%3==0
            key=(stream.read(length).decode('utf-8'),vertices,parts,total)
            assert key not in keys,key
            keys.add(key)
            for level in range(2):
                size,n=ints(stream,2)
                if not size:
                    assert n==0
                    continue
                assert size%3==0 and 0<size<total and n>0,key
                raw=gzip.decompress(stream.read(n))
                body=io.BytesIO(raw)
                nv,channels=ints(body,2)
                assert 0<nv<=vertices and 0<channels<=14,key
                for i in range(channels):
                    channel,fmt,width=body.read(3)
                    assert channel<=13 and fmt<=11 and 1<=width<=4,key
                stride=integer(body)
                assert 0<stride<=256 and stride%4==0,key
                body.seek(stride*nv,1)
                counts=ints(body,parts)
                assert sum(counts)==size and all(c>=0 and c%3==0 for c in counts),key
                idx=array.array('I' if nv>65535 else 'H',body.read())
                if sys.byteorder!='little':idx.byteswap()
                assert len(idx)==size and max(idx)<nv,key
                tables[level]+=1
                triangles[level]+=size//3
                restored[level]+=len(raw)
        assert stream.read(1)==b''
    print(f"OK unique={len(keys)} buffers={tables} triangles={triangles} rawBytes={restored}")

if __name__=='__main__':
    if not __debug__:raise SystemExit('Run without -O')
    check(Path(sys.argv[1]) if len(sys.argv)>1 else Path(__file__).resolve().parents[1]/'FamilyLod.dat')
