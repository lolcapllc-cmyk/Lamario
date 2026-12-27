import struct,zlib,sys,numpy as np
def load(path):
    b=open(path,'rb').read(); ver=struct.unpack_from('<I',b,23)[0]; big=ver>=7500; h='<QQQB' if big else '<IIIB'; hs=struct.calcsize(h)
    def prop(o):
        t=chr(b[o]); o+=1
        if t in 'YCIFDLB': f={'Y':'<h','C':'<b','B':'<b','I':'<i','F':'<f','D':'<d','L':'<q'}[t]; return struct.unpack_from(f,b,o)[0],o+struct.calcsize(f)
        if t in 'SR': n=struct.unpack_from('<I',b,o)[0]; return b[o+4:o+4+n],o+4+n
        n,e,c=struct.unpack_from('<III',b,o); o+=12; raw=b[o:o+c] if e else b[o:o+c]; raw=zlib.decompress(raw) if e else raw
        return np.frombuffer(raw,{'f':'<f4','d':'<f8','i':'<i4','l':'<i8','b':'i1'}[t],n),o+c
    def node(o):
        end,n,pl,nl=struct.unpack_from(h,b,o); 
        if end==0: return None,o+hs
        o+=hs; name=b[o:o+nl].decode(); o+=nl; ps=[]
        for _ in range(n): v,o=prop(o); ps.append(v)
        kids=[]
        while o<end:
            k,o=node(o)
            if k is None: break
            kids.append(k)
        return (name,ps,kids),end
    o=27; out=[]
    while o<len(b):
        k,o=node(o)
        if k is None: break
        out.append(k)
    return out
if __name__=='__main__':
    for top in load(sys.argv[1]):
        if top[0]!='Objects': continue
        for g in top[2]:
            if g[0]!='Geometry': continue
            print(g[1][1][:60])
            for k in g[2]:
                if k[0].startswith('LayerElement'):
                    print('  ',k[0],k[1],[(q[0],q[1][0] if not isinstance(q[1][0],np.ndarray) else (q[1][0].shape,float(np.nanmin(q[1][0])),float(np.nanmax(q[1][0])),int(np.isnan(q[1][0].astype(float)).sum()))) for q in k[2] if q[1]])
                elif k[1] and isinstance(k[1][0],np.ndarray): print('  ',k[0],k[1][0].shape)
