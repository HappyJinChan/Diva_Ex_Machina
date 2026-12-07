# 用法：python fbxdump.py 檔案.fbx  → 印出 FBX 單位和每個節點的 Lcl 變換
import struct, zlib, sys
def read(path):
    d=open(path,'rb').read(); ver=struct.unpack('<I',d[23:27])[0]; big=ver>=7500
    def node(o):
        if big: end,np_,pl=struct.unpack('<QQQ',d[o:o+24]); o+=24
        else: end,np_,pl=struct.unpack('<III',d[o:o+12]); o+=12
        nl=d[o]; o+=1
        if end==0: return None,o
        name=d[o:o+nl].decode(); o+=nl
        props=[]
        for _ in range(np_):
            t=chr(d[o]); o+=1
            if t in 'YCIFDL':
                f={'Y':'<h','C':'<?','I':'<i','F':'<f','D':'<d','L':'<q'}[t]; s=struct.calcsize(f); props.append(struct.unpack(f,d[o:o+s])[0]); o+=s
            elif t in 'SR':
                n=struct.unpack('<I',d[o:o+4])[0]; o+=4; v=d[o:o+n]; o+=n; props.append(v.decode('latin1') if t=='S' else v)
            else:
                n,enc,cl=struct.unpack('<III',d[o:o+12]); o+=12; raw=d[o:o+cl]; o+=cl
                if enc: raw=zlib.decompress(raw)
                f={'f':'f','d':'d','l':'q','i':'i','b':'?'}[t]; props.append(('arr',t,n))
        ch=[]
        while o<end:
            c,o2=node(o)
            if c is None: o=o2; break
            ch.append(c); o=o2
        return (name,props,ch),end
    o=27; out=[]
    while o<len(d)-200:
        n,o=node(o)
        if n is None: break
        out.append(n)
    return out
def find(ns,name): return [n for n in ns if n[0]==name]
p=sys.argv[1]; top=read(p)
gs=find(top,'GlobalSettings')[0]
for P in find(gs[2],'Properties70')[0][2]:
    if P[1][0] in ('UnitScaleFactor','OriginalUnitScaleFactor','UpAxis','FrontAxis','CoordAxis'): print(' ',P[1][0],P[1][-1])
for m in find(find(top,'Objects')[0][2],'Model'):
    nm=m[1][1].split('\x00')[0]; t={}
    for P in (find(m[2],'Properties70') or [(0,0,[])])[0][2]:
        if P[1][0] in ('Lcl Translation','Lcl Rotation','Lcl Scaling','PreRotation'): t[P[1][0]]=tuple(round(x,4) for x in P[1][-3:])
    print(m[1][2],nm,t)
