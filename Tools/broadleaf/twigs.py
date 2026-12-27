# Lays scanned leaves along shoots, the way each kind grows them, and photographs shoots and whole boughs from above.
# python twigs.py leaves.npz Assets/Forest/Broadleaf   (in the project folder). Also gives trees.py the place of every leaf.
import numpy as np, math, sys, os
from scipy import ndimage as ndi
TW,TH,BW=.42,.84,1.06      # size of a twig picture and of a bough picture (m)
from PIL import Image
Image.MAX_IMAGE_PIXELS=None
# family: leaves used, length of a leaf (m), distance between leaves, tint, wavy droop, saturation target
FAM={'horn':dict(sheet='horn',use=[3,4,8,9,10,11,12,13,17,18,20,21],size=.078,gap=.030,tint=(.94,1.0,.90)),
 'beech':dict(sheet='beech',use=[0,1,2,3],size=.082,gap=.038,tint=(1.22,1.16,1.05)),
 'alder':dict(sheet='alder',use=[0,1,2,7,8,10,11,12],size=.085,gap=.040,tint=(.86,1.0,.92)),
 'maple':dict(sheet='maple',use=[0,1,2,6,8,10],size=.066,gap=.062,tint=(1,1,1),green=1),
 'gold':dict(sheet='maple',use=[0,1,2,6,8,10],size=.066,gap=.062,tint=(1.0,.92,.62))}
def rotz(d,a): c,s=math.cos(a),math.sin(a); return np.array([d[0]*c-d[1]*s,d[0]*s+d[1]*c,d[2]])
def unit(v): return v/(np.linalg.norm(v)+1e-12)
def shoot(g,o,d,L,gap,size,out,stem,level,opposite):
    """leaves: base, direction, side, size, number; stems: polylines with radius"""
    n=max(2,int(L/gap)); p=np.array(o,float); d=unit(np.array(d,float)); line=[p.copy()]; side=1
    for i in range(n):
        t=(i+1)/n; d=unit(rotz(d,g.normal(0,.05)+side*.07)+np.array([0,0,-.035+g.normal(0,.03)])); p=p+d*gap; line.append(p.copy())
        for s in ((-1,1) if opposite else (side,)):
            if g.random()<.07: continue
            a=s*math.radians(g.normal(58,11)*(1-.45*t)); e=unit(rotz(d,a)*np.array([1,1,.3])+np.array([0,0,g.normal(-.16,.24)])); w=unit(np.cross(e,np.array([g.normal(0,.34),g.normal(0,.34),1])))
            sz=size*(.62+.55*math.sin(math.pi*min(1,t*.72+.22)))*g.uniform(.72,1.18); out.append((p+e*size*.10,e,w,sz,int(g.integers(1<<20))))
        if level<1 and .08<t<.82 and g.random()<.42: a=side*-math.radians(g.uniform(34,58)); shoot(g,p,unit(rotz(d,a)+np.array([0,0,g.normal(0,.12)])),L*(1-t*.75)*g.uniform(.30,.55),gap,size*.92,out,stem,level+1,opposite)
        side=-side
    e=unit(d+np.array([0,0,-.1])); out.append((p,e,unit(np.cross(e,[0,0,1.])),size*.95,int(g.integers(1<<20)))); stem.append((line,.0026 if level==0 else .0014))
def twig(fam,k):
    f=FAM[fam]; g=np.random.default_rng(100+k*7+sorted(FAM).index(fam)*31 if fam!='gold' else 100+k*7+sorted(FAM).index('maple')*31); o=[];s=[]
    shoot(g,(0,.0,0),(g.normal(0,.05),1,.06),.60,f['gap'],f['size'],o,s,0,fam in('maple','gold')); o=[l for l in o if abs((l[0]+l[1]*l[3])[0])+l[3]*.25<TW/2]; return o,[(q,r) for q,r in s if max(abs(p[0]) for p in q)<TW/2]
def bough(fam,k):
    g=np.random.default_rng(900+k); O=[];S=[]; ax=[np.zeros(3)]; d=np.array([0,1.,0])
    for i in range(10): d=unit(rotz(d,g.normal(0,.12))); ax.append(ax[-1]+d*.075)
    S.append((ax,.006)); y=1; sd=1
    while y<=10:
        for _ in range(int(g.integers(1,3))):
            o,s=twig(fam,int(g.integers(4))); a=sd*math.radians(g.uniform(24,74)*(1-.055*y)); z=g.uniform(.55,.95)*(1-.03*y); tl=g.normal(0,.35)
            def T(v): v=np.array([v[0]*math.cos(tl)+v[2]*math.sin(tl),v[1],v[2]*math.cos(tl)-v[0]*math.sin(tl)]); return rotz(v,a)
            b=ax[y]+np.array([0,0,g.normal(0,.05)]); O+=[(b+T(p)*z,T(e),T(w),sz*z,i) for p,e,w,sz,i in o]; S+=[([b+T(q)*z for q in l],r*z) for l,r in s]; sd=-sd
        y+=1
    return O,S
if __name__=='__main__':
    box=np.load(sys.argv[1]); dst=sys.argv[2]; os.makedirs(dst,exist_ok=True)
    src=open(os.path.join(os.path.dirname(os.path.abspath(__file__)),'cut.py')).read().split('out={}')[0]; ns={}; exec(src,ns); sheets=ns['sheets']
    lin=lambda x:np.where(x<=.04045,x/12.92,((x+.055)/1.055)**2.4); enc=lambda x:np.where(x<.0031308,12.92*x,1.055*np.maximum(x,1e-7)**(1/2.4)-.055)
    for fam,f in FAM.items():
        c,n,t=[Image.open(p).convert(m).resize((2048,2048),Image.LANCZOS) for p,m in zip(sheets[f['sheet']],('RGBA','RGB','RGB'))]; leaves=[]
        for i in f['use']:
            x0,y0,x1,y1=[int(v) for v in box[f['sheet']][i][:4]]; r=(x0-4,y0-4,x1+4,y1+4); C=np.asarray(c.crop(r)).astype(np.float32)/255; N=np.asarray(n.crop(r)).astype(np.float32)/255*2-1; TT=lin(np.asarray(t.crop(r)).astype(np.float32)/255)
            a=C[...,3]; lb,_=ndi.label(a>.2); a=np.where(ndi.binary_dilation(lb==np.bincount(lb.ravel())[1:].argmax()+1,iterations=2),a,0); rgb=lin(C[...,:3])
            m=a>.5; mean=rgb[m].mean(0); lum=mean@np.array([.2126,.7152,.0722])
            if f.get('green'):       # an autumn scan, still green: its veins and spots on the colour of a summer leaf
                l=(rgb@np.array([.2126,.7152,.0722]))/lum; rgb=np.clip(l,.35,1.9)[...,None]**.75*np.array([.050,.098,.022])*(.9+.2*(i%3)/2); TT=np.clip(l,.4,1.7)[...,None]*np.array([.16,.26,.035])
            else:
                rgb=rgb*np.array(f['tint'])
                # leaves of one twig differ, but not from black-green to lime
                rgb=rgb*(.082/max(lum,1e-3))**(.55 if fam!='gold' else .1)
                if fam=='gold': TT=rgb*np.array([1.5,1.3,.8])
                else: TT=TT*(.17/max(TT[m].mean(0)@np.array([.2126,.7152,.0722]),1e-3))**.6
            leaves.append(np.dstack([rgb,N,TT,a]).astype(np.float32))
        A=np.zeros((2048,2048,11),np.float32)     # rgb, normal, through, occlusion, alpha
        def paint(cell,O,S,wide,high,x0,y0):
            """cell (h,w) at x0,y0: the plane x -wide/2..wide/2, y 0..high; nearest (highest z) on top"""
            q=2; h,w=cell[0]*q,cell[1]*q; px=w/wide; buf=np.zeros((h,w,10),np.float32); al=np.zeros((h,w),np.float32); occ=np.ones((h,w),np.float32); items=[('l',o[0][2]+o[1][2]*o[3]*.5,o) for o in O]+[('s',-.004+max(p[2] for p in l)*.5,(l,r)) for l,r in S]; items.sort(key=lambda i:i[1])
            from scipy.ndimage import gaussian_filter, affine_transform
            for kind,z,o in items:
                if kind=='s':
                    l,r=o
                    for a,b in zip(l[:-1],l[1:]):
                        P=np.array([(a[0]+wide/2)*px,h-a[1]*px]); Q=np.array([(b[0]+wide/2)*px,h-b[1]*px]); R=max(r*px,1.0); lo=np.floor(np.minimum(P,Q)-R-2).astype(int); hi=np.ceil(np.maximum(P,Q)+R+2).astype(int); X0,Y0=max(lo[0],0),max(lo[1],0); X1,Y1=min(hi[0],w),min(hi[1],h)
                        if X1<=X0 or Y1<=Y0: continue
                        yy,xx=np.mgrid[Y0:Y1,X0:X1]; v=Q-P; u=np.clip(((xx-P[0])*v[0]+(yy-P[1])*v[1])/(v@v+1e-6),0,1); dd=np.hypot(xx-P[0]-u*v[0],yy-P[1]-u*v[1]); m=np.clip(R-dd+.5,0,1)[...,None]; val=np.zeros(m.shape[:2]+(10,),np.float32); val[...,:3]=(.085,.060,.034); val[...,5]=1; val[...,6:9]=.01; val[...,9]=1
                        buf[Y0:Y1,X0:X1]=buf[Y0:Y1,X0:X1]*(1-m)+val*m; al[Y0:Y1,X0:X1]=np.maximum(al[Y0:Y1,X0:X1],m[...,0])
                    continue
                p,e,s,sz,i=o; L=leaves[i%len(leaves)]; lh,lw=L.shape[:2]; W=sz*lw/lh; nn=np.cross(s,e); 
                if nn[2]<0: s=-s; nn=-nn
                # picture (row, column) of the leaf -> cell pixels
                org=p-s*W/2; ax=np.array([(org[0]+wide/2)*px,h-org[1]*px]); U=np.array([s[0],-s[1]])*W*px; V=np.array([e[0],-e[1]])*sz*px; M=np.array([U,V]).T
                if abs(np.linalg.det(M))<6: continue
                cs=np.array([ax,ax+U,ax+V,ax+U+V]); X0,Y0=np.maximum(np.floor(cs.min(0)).astype(int)-1,0); X1,Y1=np.minimum(np.ceil(cs.max(0)).astype(int)+2,(w,h))
                if X1<=X0 or Y1<=Y0: continue
                yy,xx=np.mgrid[Y0:Y1,X0:X1]; k=np.linalg.inv(M); uu=k[0,0]*(xx-ax[0])+k[0,1]*(yy-ax[1]); vv=k[1,0]*(xx-ax[0])+k[1,1]*(yy-ax[1]); I=(uu>0)&(uu<1)&(vv>0)&(vv<1); st=max(1,int(lh/(sz*px)*.8)); LL=L[::st,::st] if st>1 else L
                cc=np.clip((uu*LL.shape[1]).astype(int),0,LL.shape[1]-1); rr=np.clip(((1-vv)*LL.shape[0]).astype(int),0,LL.shape[0]-1); val=LL[rr,cc]; a=np.where(I,val[...,9],0)
                fold=np.sign(uu-.5)*.22; N=val[...,3:6]; wn=N[...,0:1]*s+N[...,1:2]*e+N[...,2:3]*nn-fold[...,None]*s; wn/=np.linalg.norm(wn,axis=-1,keepdims=True)+1e-6
                # what lies below gets darker near this leaf
                b=8 if sz*px>60 else 4; soft=gaussian_filter(np.pad(a,b),b*.6)[b:-b,b:-b]; buf[Y0:Y1,X0:X1,9]*=1-.42*soft*(1-a)
                new=np.concatenate([val[...,:3],wn,val[...,6:9],np.ones_like(a)[...,None]],-1); a=a[...,None]; buf[Y0:Y1,X0:X1]=buf[Y0:Y1,X0:X1]*(1-a)+new*a; al[Y0:Y1,X0:X1]=1-(1-al[Y0:Y1,X0:X1])*(1-a[...,0])
            r=lambda x:x.reshape(cell[0],q,cell[1],q,-1).mean((1,3)); aa=r(al[...,None]); A[y0:y0+cell[0],x0:x0+cell[1],:10]=r(buf*al[...,None])/np.maximum(aa,1e-3); A[y0:y0+cell[0],x0:x0+cell[1],10]=aa[...,0]
        for k in range(4): o,s=twig(fam,k); paint((1024,512),o,s,TW,TH,k*512,0); o,s=bough(fam,k); paint((512,512),o,s,BW,BW,k*512,1536)
        for k in range(8):
            L=leaves[k%len(leaves)]; im=[np.asarray(Image.fromarray(L[...,j]).resize((248,504),Image.LANCZOS)) for j in range(10)]; T=A[1028:1532,k*256+4:k*256+252]
            for j in range(9): T[...,j]=im[j]
            T[...,9]=1; T[...,10]=np.clip(im[9],0,1)
        from scipy import ndimage as nd
        a=np.clip(A[...,10],0,1); idx=nd.distance_transform_edt(a<.5,return_distances=False,return_indices=True); B=A[idx[0],idx[1]]; q=lambda x:(np.clip(x,0,1)*255+.5).astype(np.uint8)
        nn=B[...,3:6]; nn[...,2]=np.abs(nn[...,2])+.15; nn/=np.linalg.norm(nn,axis=-1,keepdims=True)+1e-6; name=dst+'/'+fam.capitalize()
        Image.fromarray(np.dstack([q(enc(B[...,:3]*(.62+.38*B[...,9:10]))),q(a)])).save(name+'_Color.png'); Image.fromarray(q(nn*.5+.5)).save(name+'_Normal.png'); Image.fromarray(q(enc(B[...,6:9]))).save(name+'_Through.png')
        s=np.zeros(a.shape+(4,),np.uint8); s[...,3]=255; s[...,1]=q(B[...,9]); Image.fromarray(s).save(name+'_AO.png'); print(fam,'cover twig %.2f bough %.2f'%(a[:1024].mean(),a[1536:].mean()),B[:1024,:,:3][a[:1024]>.5].mean(0),flush=True)
