import numpy as np
from PIL import Image
from scipy import ndimage as nd
from scipy.spatial import cKDTree
A='C:/Users/schum/Lamario_Work/'
im=np.asarray(Image.open(A+'Assets/Scans/fir_sapling_medium/fir_sapling_medium_twigs_Color.png')); H,W=im.shape[:2]
a=nd.binary_dilation(im[...,3]>100,iterations=3*W//1024); lab,n=nd.label(a); s=[]
for k,o in enumerate(nd.find_objects(lab)):
    y,x=o; h=y.stop-y.start; w=x.stop-x.start
    if h>W*.1 and w>W*.06 and w<W*.45 and x.start>W*.16:
        m=lab[o]==k+1; foot=np.flatnonzero(m[-max(3,h//40):].any(0)).mean()/w     # where the stalk meets the picture's lower edge
        s.append((x.start/W,1-y.stop/H,x.stop/W,1-y.start/H,foot)); print('sprig',np.round(s[-1],3),'aspect',round(w/h,2))
r=np.random.default_rng(4)
out=open(A+'Tools/landscape/data/firs.bin','wb'); W32=lambda x,t: out.write(np.ascontiguousarray(x,t).tobytes())
W32([3],'<i4')
def tube(c,rad,sides):
    """centres (k,3), radii -> verts, normals, uv, tris"""
    k=len(c); d=np.gradient(c,axis=0); d/=np.linalg.norm(d,axis=1,keepdims=True)+1e-9
    ref=np.array([0,1.,0]) if abs(d[:,1]).mean()<.8 else np.array([1.,0,0]); u=np.cross(d,ref); u/=np.linalg.norm(u,axis=1,keepdims=True)+1e-9; w=np.cross(d,u)
    t=np.arange(sides+1)/sides*2*np.pi; N=u[:,None]*np.cos(t)[None,:,None]+w[:,None]*np.sin(t)[None,:,None]
    V=c[:,None]+N*rad[:,None,None]; L=np.concatenate([[0],np.cumsum(np.linalg.norm(np.diff(c,axis=0),axis=1))])
    uv=np.stack(np.broadcast_arrays(t[None]/(2*np.pi)*max(2*np.pi*rad.mean(),.05),L[:,None]),-1)
    i,j=np.meshgrid(np.arange(k-1),np.arange(sides),indexing='ij'); q=i*(sides+1)+j
    T=np.stack([q,q+1,q+sides+1,q+1,q+sides+2,q+sides+1],-1).reshape(-1,3)
    return V.reshape(-1,3),N.reshape(-1,3),uv.reshape(-1,2),T
for g in range(3):
    z=np.load(f'fir{g}.npz'); v=z['v'][:,[0,2,1]]; lab=z['lab']; mat=z['mat']
    order=np.argsort(lab,kind='stable'); size=np.bincount(lab); start=np.concatenate([[0],np.cumsum(size)[:-1]]); m=mat[order[start]]
    t0=np.flatnonzero(size==561)[0]; q=v[order[start[t0]:start[t0]+561]]; foot=q[q[:,1]<q[:,1].min()+.12].mean(0); foot[1]=q[:,1].min()+.05; v=v-foot
    vs,ns,us,ts=[],[],[],[]; at=0; carry=[]; dropped=0; stems=[]; dirs=[]
    parent=None; feet=[]; owner=[]; count=0
    for p in sorted(np.flatnonzero(size!=10),key=lambda p:(size[p]!=561,m[p]==1)):
        q=v[order[start[p]:start[p]+size[p]]]; c=q.mean(0); _,_,e=np.linalg.svd(q-c,full_matrices=False); x=(q-c)@e[0]
        trunk=size[p]==561; k=40 if trunk else 12 if m[p]!=1 else 7; lo,hi=x.min(),x.max(); cs,rs=[],[]
        for b in np.linspace(lo,hi,k):
            near=q[np.argsort(abs(x-b))[:max(5,11 if trunk else 5)]]; cc=near.mean(0); cs.append(cc); rs.append(np.linalg.norm((near-cc)-np.outer((near-cc)@e[0],e[0]),axis=1).mean())
        cs=np.array(cs); rs=np.maximum(np.array(rs),.0025)
        if np.hypot(cs[-1,0],cs[-1,2])<np.hypot(cs[0,0],cs[0,2]) and not trunk: cs=cs[::-1]; rs=rs[::-1]
        if trunk and cs[0,1]>cs[-1,1]: cs=cs[::-1]; rs=rs[::-1]
        if trunk: rs=rs*1.8*(1+.7*np.exp(-np.maximum(cs[:,1],0)/.25))
        if trunk: print('trunk radius',rs[[1,8,20,38]].round(3),'top',cs[-1].round(2))
        if not trunk:
            # A piece starts on what carries it: trunk for a bough, bough or trunk for a twig; and runs out thin.
            if m[p]==1 and parent is None: parent=cKDTree(np.concatenate(carry))
            tree=parent if m[p]==1 else cKDTree(carry[0]); d0,i0=tree.query(cs[0]); d1,i1=tree.query(cs[-1])
            if d1<d0*.6: cs=cs[::-1]; rs=rs[::-1]; d0,i0=d1,i1
            if d0>.45: dropped+=1; continue
            cs[-1]+=(cs[-1]-cs[-2])*.4; cs=np.concatenate([tree.data[i0][None],cs]); rs=np.concatenate([rs[:1]*1.15,rs]); rs=rs*np.linspace(1,.35,len(rs))
        if m[p]!=1:
            f=np.linspace(0,len(cs)-1,400 if trunk else 60); i=np.minimum(f.astype(int),len(cs)-2); carry.append(cs[i]+(cs[i+1]-cs[i])*(f-i)[:,None])
        feet.append(np.hypot(*(cs[0]-0)[[0,2]])*0+cs[:2,1].min())
        k=len(cs)
        V,N,U,T=tube(cs,rs,14 if trunk else 6 if m[p]!=1 else 3); vs.append(V); ns.append(N); us.append(U); ts.append(T+at); at+=len(V); owner.append(np.full(len(T),len(feet)-1))
        if m[p]==1: f=np.linspace(0,1,12)[:,None]; i=np.minimum((f*(k-1)).astype(int),k-2)[:,0]; stems.append(cs[i]+(cs[i+1]-cs[i])*(f*(k-1)-i[:,None]))
    V,N,U,T=map(np.concatenate,(vs,ns,us,ts)); high=V[:,1].max(); feet=np.array(feet); owner=np.concatenate(owner); print('left out, touching nothing:',dropped)
    keep=(feet>high*(.17+.22*r.random(len(feet))**2)); keep[0]=True; bare=T[keep[owner]]                # in a wood the lowest dead boughs break off
    tr=cKDTree(np.concatenate(stems))
    P=v[order[np.add.outer(start[(size==10)],np.arange(10))]]; P=P[r.random(len(P))<.50]
    c=P.mean(1); _,_,e=np.linalg.svd(P-c[:,None],full_matrices=False); d=e[:,0]; x=np.einsum('nij,nj->ni',P-c[:,None],d); L=np.ptp(x,1)
    p0=c-d*L[:,None]/2; p1=c+d*L[:,None]/2; flip=tr.query(p1)[0]<tr.query(p0)[0]; d[flip]*=-1; p0[flip]=p1[flip]
    n=np.array([0,1.,0])+r.normal(0,.38,(len(d),3)); n-=d*np.einsum('ni,ni->n',n,d)[:,None]; n/=np.linalg.norm(n,axis=1,keepdims=True); w=np.cross(d,n)
    S=np.array(s)[r.choice(len(s),len(d),p=[.14,.08,.16,.42,.20])]; ln=np.clip(L*1.1,.085,.26)*r.uniform(.8,1.2,len(d)); wd=ln*(S[:,2]-S[:,0])/(S[:,3]-S[:,1])*W/H
    rad=c*[1,0,1]; rad/=np.linalg.norm(rad,axis=1,keepdims=True)+1e-6; nn=n*.6+rad*.55+[0,.25,0]; nn/=np.linalg.norm(nn,axis=1,keepdims=True)
    cv,cu=[],[]
    for ix,iy in ((0,0),(1,0),(0,1),(1,1)):
        cv.append(p0+w*((ix-S[:,4])*wd)[:,None]+d*(iy*ln-ln*.04)[:,None]); cu.append(np.stack([S[:,0]+(S[:,2]-S[:,0])*ix,S[:,1]+(S[:,3]-S[:,1])*iy],-1))
    cv=np.stack(cv,1).reshape(-1,3); cu=np.stack(cu,1).reshape(-1,2); q=np.arange(len(d))[:,None]*4; ct=np.concatenate([q+[0,2,1],q+[1,2,3]],1).reshape(-1,3)
    for a_,b_,c_,t_ in ((V,N,U,T),(V,N,U,bare),(cv,np.repeat(nn,4,0),cu,ct)): W32([len(a_),len(t_)],'<i4'); W32(a_,'<f4'); W32(b_,'<f4'); W32(c_,'<f4'); W32(t_,'<i4')
    print('fir',g,'wood',len(T),'sprigs',len(d),'height',V[:,1].max().round(2),'mean length',ln.mean().round(3))
