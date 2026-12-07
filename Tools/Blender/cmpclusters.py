# 用法：python cmpclusters.py 原檔.fbx 新檔_PBR.fbx  → 比對 skin cluster 數量、名稱順序、綁定矩陣（要完全一致，Prefab 才能直接換 mesh）
import struct,zlib,sys,numpy as np
def read(path):
    d=open(path,'rb').read(); ver=struct.unpack('<I',d[23:27])[0]; big=ver>=7500
    def node(o):
        if big: end,np_,pl=struct.unpack('<QQQ',d[o:o+24]); o+=24
        else: end,np_,pl=struct.unpack('<III',d[o:o+12]); o+=12
        nl=d[o]; o+=1
        if end==0: return None,o
        name=d[o:o+nl].decode(); o+=nl; props=[]
        for _ in range(np_):
            t=chr(d[o]); o+=1
            if t in 'YCIFDL':
                f={'Y':'<h','C':'<?','I':'<i','F':'<f','D':'<d','L':'<q'}[t]; s=struct.calcsize(f); props.append(struct.unpack(f,d[o:o+s])[0]); o+=s
            elif t in 'SR':
                n=struct.unpack('<I',d[o:o+4])[0]; o+=4; v=d[o:o+n]; o+=n; props.append(v.decode('latin1') if t=='S' else v)
            else:
                n,enc,cl=struct.unpack('<III',d[o:o+12]); o+=12; raw=d[o:o+cl]; o+=cl
                if enc: raw=zlib.decompress(raw)
                props.append(np.frombuffer(raw,{'f':'<f4','d':'<f8','l':'<i8','i':'<i4','b':'?'}[t]))
        ch=[]
        while o<end:
            c,o2=node(o)
            if c is None: o=o2; break
            ch.append(c); o=o2
        return (name,props,ch),end
    o=27; out=[]
    while True:
        n,o=node(o)
        if n is None: break
        out.append(n)
    return out
def clusters(p):
    objs=[n for n in read(p) if n[0]=='Objects'][0][2]; res=[]
    for n in objs:
        if n[0]=='Deformer' and n[1][2]=='Cluster':
            g=lambda k:[c for c in n[2] if c[0]==k]
            res.append((n[1][1].split('\x00')[0], g('TransformLink')[0][1][0], g('Transform')[0][1][0]))
    return res
a=clusters(sys.argv[1]); b=clusters(sys.argv[2])
print('clusters',len(a),len(b),'same names/order',[x[0] for x in a]==[x[0] for x in b])
print('max TransformLink diff',max(np.abs(x[1]-y[1]).max() for x,y in zip(a,b)),'max Transform diff',max(np.abs(x[2]-y[2]).max() for x,y in zip(a,b)))
