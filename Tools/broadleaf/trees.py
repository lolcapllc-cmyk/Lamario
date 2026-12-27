# Grows broadleaf trees, bushes and saplings: python trees.py out.bin [preview.npz].  Space colonisation (Runions 2007): every branch grows towards
# light nobody else has taken, so each crown is as uneven as the gaps it found. Then limbs die, break and drop, as they do.
import numpy as np, math, struct, sys, os
from scipy.spatial import cKDTree
sys.path.insert(0,os.path.dirname(os.path.abspath(__file__))); import twigs
def unit(v): v=np.asarray(v,float); return v/(np.linalg.norm(v,axis=-1,keepdims=True)+1e-12)
METRE=len(sys.argv)>2 and sys.argv[2]=='old'      # the old trees carry their bark in metres, so that a thick limb is not a twig blown up
AROUND=lambda R: 2*math.pi*float(np.max(R)) if METRE else 1.
class M:
    def __init__(s): s.p=[];s.n=[];s.u=[];s.t=[]; s.c=0
    def add(s,p,n,u,t): s.p.append(np.asarray(p,float)); s.n.append(np.asarray(n,float)); s.u.append(np.asarray(u,float)); s.t.append(np.asarray(t,int)+s.c); s.c+=len(p)
    def tube(s,P,R,sides,foot=None):
        P=np.asarray(P); m=len(P); d=np.empty_like(P); d[1:-1]=P[2:]-P[:-2]; d[0]=P[1]-P[0]; d[-1]=P[-1]-P[-2]; d=unit(d)
        ref=np.array([1.,0,0]) if abs(d[0][0])<.7 else np.array([0,0,1.]); A=np.empty_like(P); a=unit(np.cross(ref,d[0]))
        for i in range(m): a=unit(a-d[i]*(a@d[i])); A[i]=a             # carried along without twisting
        C=np.cross(d,A); w=np.arange(sides+1)/sides*2*math.pi; o=A[:,None]*np.cos(w)[None,:,None]+C[:,None]*np.sin(w)[None,:,None]
        r=np.repeat(np.asarray(R)[:,None],sides+1,1); 
        if foot is not None: r=r*foot(P,o)
        L=np.r_[0,np.cumsum(np.linalg.norm(P[1:]-P[:-1],axis=1))]; u=np.stack(np.broadcast_arrays(np.arange(sides+1)[None]/sides*AROUND(R),L[:,None]*(1. if METRE else .8)),-1)
        k=sides+1; i,j=np.meshgrid(np.arange(m-1),np.arange(sides),indexing='ij'); x=(i*k+j).ravel(); t=np.c_[x,x+1,x+k,x+1,x+k+1,x+k].reshape(-1,3); s.add((P[:,None]+o*r[...,None]).reshape(-1,3),o.reshape(-1,3),u.reshape(-1,2),t)
    def get(s):
        if not s.p: return np.zeros((0,3)),np.zeros((0,3)),np.zeros((0,2)),np.zeros((0,3),int)
        return np.concatenate(s.p),np.concatenate(s.n),np.concatenate(s.u),np.concatenate(s.t)
def grow(g,H,base,Rc,N,D,stems,lean,lobes,fork,flat,crook=1.):
    """returns positions, parent"""
    # where light is to be had: a handful of uneven lobes, more of them towards the open side
    ld=g.uniform(0,6.283); pts=[]
    vol=[]
    for i in range(lobes):
        t=(i+g.uniform(.1,.9))/lobes; a=ld+g.normal(0,1.25) if g.random()<.62 else g.uniform(0,6.283); h=base+(H-base)*(.10+.80*t); wide=Rc*(math.sin(math.pi*min(1,.22+.70*t))**.8)
        r=wide*g.uniform(.42,.68); c=np.array([math.cos(a)*(wide-r)*g.uniform(.6,1.25),h,math.sin(a)*(wide-r)*g.uniform(.6,1.25)]); vol.append((c,np.array([r,r*g.uniform(.55,.95)*flat,r])))
    vol.append((np.array([lean[0]*H,H-(H-base)*.16,lean[1]*H]),np.array([Rc*.34,(H-base)*.16,Rc*.34])))
    w=np.array([np.prod(e)**.8 for c,e in vol]); w/=w.sum()
    for (c,e),k in zip(vol,w):
        q=unit(g.normal(size=(int(N*k)+1,3)))*g.uniform(.25,1,(int(N*k)+1,1))**.45; pts.append(c+q*e)
    A=np.concatenate(pts); A=A[A[:,1]>base*.8]
    P=[];par=[]
    for s in range(stems):
        a=g.uniform(0,6.283); q=np.array([math.cos(a),0,math.sin(a)])*(0 if stems==1 else g.uniform(.03,.16)); P.append(q+[0,-.35,0]); par.append(-1); last=len(P)-1
        if stems==1: d=unit([lean[0],1,lean[1]]); top=base+(H-base)*fork
        else: t=g.uniform(.10,.42); d=unit([math.cos(a)*t,1,math.sin(a)*t]); top=H*g.uniform(.25,.5)
        w1,w2=g.normal(0,.05,2)*crook; d0=d.copy()
        while P[last][1]<top:
            h=P[last][1]; d=unit(d*.86+d0*.14+np.array([w1*.17*math.cos(h*.9)+g.normal(0,.020),0,w2*.17*math.sin(h*.7)+g.normal(0,.020)])); P.append(P[last]+d*D); par.append(last); last=len(P)-1
    P=[np.array(p) for p in P]; dirn=[np.array([0,1.,0])]*len(P); alive=np.ones(len(A),bool); reach=max(2.4,Rc*.8); kill=D*2.0
    for it in range(170):
        T=cKDTree(np.array(P)); ds,ix=T.query(A[alive],distance_upper_bound=reach if it>6 else 99); ok=np.isfinite(ds)
        if not ok.any(): break
        near=ix[ok]; v=unit(A[alive][ok]-np.array(P)[near]); acc={}
        for i,k in zip(near,v): acc.setdefault(int(i),[]).append(k)
        new=0
        for i,ks in acc.items():
            if P[i][1]<base*.72 and stems==1: continue
            old=unit(P[i]-P[par[i]]) if par[i]>=0 else np.array([0,1.,0]); d=unit(np.mean(ks,0)+old*.42+np.array([0,.10,0])+g.normal(0,.16,3)); q=P[i]+d*D
            if T.query(q)[0]<D*.45: continue
            P.append(q); par.append(i); new+=1
        T=cKDTree(np.array(P)); idx=np.nonzero(alive)[0]; alive[idx[T.query(A[idx])[0]<kill]]=False
        if new==0 or not alive.any(): break
    return np.array(P),np.array(par),ld
FOOT=lambda R,amp,ang:(lambda P,o:1+np.exp(-np.maximum(P[:,1],0)/(.9*R+.10))[:,None]*(.26+.72*sum(a*np.exp(-((np.arctan2(o[...,2],o[...,0])-x+math.pi)%(2*math.pi)-math.pi)**2/.10) for a,x in zip(amp,ang))))
def tree(seed,fam,H,base,Rc,R,N,D=.24,stems=1,lobes=9,fork=.5,flat=1.,dead=.06,broken=1,kind='tree',leafy=1.,tw=1.,bare=False,crook=1.,roots=0,plate=False):
    g=np.random.default_rng(seed); lean=g.normal(0,.022,2)*(2 if kind=='bush' else 1); P,par,ld=grow(g,H,base,Rc,N,D,stems,lean,lobes,fork,flat,crook); n=len(P)
    kids=[[] for _ in range(n)]; [kids[p].append(i) for i,p in enumerate(par) if p>=0]
    tips=np.zeros(n); 
    for i in range(n-1,-1,-1):
        if not kids[i]: tips[i]=1
        if par[i]>=0: tips[par[i]]+=tips[i]
    r0=.0042; q=math.log(max(tips[0],4))/math.log(R/r0) if stems==1 else 2.0
    rad=r0*tips**(1/q); depth=np.zeros(n)
    for i in range(1,n):
        if par[i]>=0: depth[i]=depth[par[i]]+1
    # the stem thins upwards also where no limb leaves it
    if stems==1:
        y=np.clip(P[:,1]/H,0,1); i=0
        while kids[i]:
            j=max(kids[i],key=lambda k:tips[k]); rad[j]=max(rad[j],min(rad[i],R*(1-y[j])**.85)); i=j
            if tips[i]<tips[0]*.25: break
    # an old stem never ends like the neck of a bottle: it hands its thickness on to the limb that carries it further
    if roots:
        for i in range(n):
            if kids[i] and rad[i]>.03: j=max(kids[i],key=lambda k:tips[k]); rad[j]=max(rad[j],rad[i]*.955)
    # smooth the walk of the growth into limbs; heavy ones sag
    for _ in range(3):
        Q=P.copy()
        for i in range(1,n):
            if par[i]>=0 and kids[i] and P[i][1]>.5: j=max(kids[i],key=lambda k:tips[k]); Q[i]=P[i]*.5+(P[par[i]]+P[j])*.25
        P=Q
    out=np.hypot(P[:,0],P[:,2]); P[:,1]-=.012*out**2*(P[:,1]>base*.6)
    # ---- what a life in the weather does
    state=np.zeros(n,int)      # 1 = dead (bare), 2 = gone
    def sub(i,v):
        st=[i]
        while st: k=st.pop(); state[k]=max(state[k],v); st+=kids[k]
    total=tips[0] if stems==1 else tips[[i for i in range(n) if par[i]<0]].sum(); limbs=[i for i in range(1,n) if par[i]>=0 and total*.012<tips[i]<total*.10 and tips[par[i]]>tips[i]*1.6]
    g.shuffle(limbs); got=0
    for i in sorted(limbs[:len(limbs)],key=lambda k:P[k][1]+g.normal(0,(H-base)*.35)):
        if got>=total*dead: break
        if state[i]==0: sub(i,1); got+=tips[i]
    big=[i for i in range(1,n) if par[i]>=0 and total*.03<tips[i]<total*.20 and tips[par[i]]>tips[i]*1.4 and P[i][1]>1.5]; g.shuffle(big); stub=set()
    for i in big[:broken]:
        k=i
        for _ in range(int(g.integers(1,5))):
            if kids[k]: k=max(kids[k],key=lambda j:tips[j])
        for j in kids[k]: sub(j,2)
        stub.add(k)
    if bare: state=np.maximum(state,1); drop=[i for i in range(1,n) if par[i]>=0 and tips[i]<total*.02 and g.random()<.35]; [sub(i,2) for i in drop]
    # ---- limbs as tubes, each running on from the thickest
    chains=[]; st=[i for i in range(n) if par[i]<0]
    first=set(st)
    while st:
        i=st.pop(); c=[i] if par[i]<0 else [par[i],i]
        while True:
            ks=[k for k in kids[c[-1]] if state[k]<2]
            if not ks: break
            ks.sort(key=lambda k:-rad[k]); c.append(ks[0]); st+=ks[1:]
        if len(c)>1: chains.append(c)
    wood=[M() for _ in range(4)]; leaf=[M() for _ in range(4)]; nr=int(g.integers(4,7)); foot=FOOT(R,g.uniform(.45,1.1,nr),np.sort(g.uniform(0,6.283,nr)))
    cut=(0,.0062,.013,.030) if kind=='tree' else (0,.004,.007,.011)
    line=np.zeros((0,4))
    for c in chains:
        p=P[c]; r=rad[c].copy(); trunk=c[0] in first
        if trunk and stems==1: line=np.c_[p,r]
        if not trunk: r[0]=min(r[0],r[1]*1.12)
        end=c[-1]
        if end in stub or (state[end]>0 and any(state[k]==2 for k in kids[end])): p=np.r_[p,[p[-1]+unit(p[-1]-p[-2])*r[-1]*g.uniform(1.5,5)]]; r=np.r_[r,r[-1]*.12]
        for l in range(4):
            if r[1]<cut[l] and not trunk: continue
            if trunk and kind=='tree':
                # finer rings at the foot, where the roots spread
                y=np.r_[np.linspace(p[0][1],1.6,(12,8,5,4)[l]),p[p[:,1]>1.75][:,1]] if p[-1][1]>2 else p[:,1]; o=np.arange(len(p)); lo=p[:,1]<=1.75
                if p[-1][1]>2 and np.all(np.diff(p[lo][:,1])>0): low=np.linspace(p[0][1],1.6,(12,8,5,4)[l]); pp=np.stack([np.interp(low,p[lo][:,1],p[lo][:,k]) for k in range(3)],1); rr=np.interp(low,p[lo][:,1],r[lo]); hi=np.nonzero(~lo)[0][::(1,2,3,5)[l]]; hi=np.unique(np.r_[hi,len(p)-1]); wood[l].tube(np.r_[pp,p[hi]],np.r_[rr,r[hi]],(22,13,8,5)[l],foot); continue
            s=(1,2,3,5)[l]; k=np.unique(np.r_[np.arange(0,len(p),s),len(p)-1]); m=r[1]; sd=[30 if m>.3 else 16 if m>.16 and roots else 12 if m>.07 else 8 if m>.03 else 6 if m>.014 else 4 if m>.007 else 3,18 if m>.3 else 8 if m>.07 else 5 if m>.02 else 3,10 if m>.3 else 6 if m>.07 else 4 if m>.04 else 3,4 if m>.07 else 3][l]
            wood[l].tube(p[k],r[k],sd,foot if trunk and stems==1 else None)
    # ---- roots of an old tree: they leave the stem as buttresses, wander off along the ground, fork, and go under
    if roots:
        def root(p0,a,r,left,depth,start=None):
            pts=[] if start is None else list(start); rr=[] if start is None else [r*1.25,r*1.1]; p=np.array(p0,float); step=.16; n_=max(5,int(left/step)); w=g.uniform(0,6.283); a0=a
            for i in range(n_):
                t=i/(n_-1); q=r*(1-t)**.75+.012; a+=g.normal(0,.10 if not plate else .34)+.10*math.sin(i*.55+w)+(a0-a)*.10; p=p+np.array([math.cos(a),0,math.sin(a)])*step
                y=q*(.42+.35*math.sin(i*.8+w))*(1-t)-.22*max(0,t-.72)/.28 if not plate else p0[1]+g.normal(0,.035)+.30*math.sin(w+i*.5)*t*left*.5; pts.append(np.array([p[0],y,p[2]])); rr.append(q)
                if depth<2 and i>(0 if plate else 2) and g.random()<(.22 if plate else .085): root([p[0],y,p[2]],a+g.choice([-1,1])*g.uniform(.45,.95),q*g.uniform(.5,.75),left*(1-t)*g.uniform(.5,.9),depth+1)
            pts=np.array(pts); rr=np.array(rr)
            for l in range(4):
                if r<(0,.05,.10,.16)[l]*(1 if depth else .6)*(.12 if plate else 1): continue
                k=np.unique(np.r_[np.arange(0,len(pts),(1,2,3,4)[l]),len(pts)-1]); wood[l].tube(pts[k],rr[k],(12,8,5,4)[l] if r>.08 else (7,5,4,3)[l])
        if plate:       # the earth it tore out with it
            ph=g.uniform(0,6.283,6); q=np.array([[0,-.62*R,0],[0,-.60*R,0],[0,-.42*R,0],[0,-.15*R,0],[0,.12*R,0],[0,.38*R,0],[0,.75*R,0],[0,1.4*R,0]]); lump=lambda P,o:1+sum((.17,.13,.10,.08,.06,.05)[k]*np.sin(np.arctan2(o[...,2],o[...,0])*(2,3,5,7,11,13)[k]+ph[k]+P[:,1][:,None]*(3,7,9,12,16,21)[k]) for k in range(6))
            for l in range(4): wood[l].tube(q,np.array([.05,1.0,1.75,2.05,1.95,1.60,1.12,.9])*R,(40,24,14,8)[l],lump)
        for a in np.linspace(0,2*math.pi,roots,endpoint=False)+g.normal(0,.22,roots):
            r=R*(g.uniform(.16,.36) if not plate else .030+.075*g.random()**2.0); u=np.array([math.cos(a),0,math.sin(a)]); y=0 if not plate else g.uniform(-.35,.25)*R
            root(u*R*(1.25 if not plate else 1.75)+[0,y,0],a,r,R*g.uniform(*((5,12) if not plate else (.7,2.4))),0,[u*R*.55+[0,R*(1.0 if not plate else .1)+y,0],u*R*.95+[0,R*(.55 if not plate else .05)+y,0]])
    # ---- shoots with leaves
    T=[twigs.twig(fam,k) for k in range(4)]; places=[]; mid=np.array([lean[0]*H,(base+H)*.5,lean[1]*H]); ext=np.array([Rc,(H-base)*.55,Rc])
    if not bare:
        for i in range(1,n):
            if state[i] or par[i]<0 or rad[i]>.017*(1.7 if roots else 1 if kind=='tree' else .6): continue
            tip=not kids[i]; d0=unit(P[i]-P[par[i]])
            for s in range(3 if tip else 1):
                if not tip and g.random()>.85*leafy or tip and g.random()>leafy: continue
                q=(P[i]-mid)/ext; outw=unit(np.array([q[0],.15,q[2]])); d=unit(d0*(1.0 if tip and s==0 else .35)+outw*.35+g.normal(0,.42,3)*np.array([1,.55,1])+[0,-.05,0]); up=unit(np.array([0,1.15,0])+outw*g.uniform(.05,1.0)+g.normal(0,.40,3)); places.append((P[i]-d*.02,d,up,g.uniform(.72,1.18)*tw,int(g.integers(4)),unit(np.array([q[0],max(q[1],-.2)+.55,q[2]])),np.linalg.norm(q)))
        for _ in range(int(g.integers(3,9)) if kind=='tree' else 0):   # shoots straight from the stem
            h=g.uniform(.12,.55)*H*.6; i=int(np.argmin(np.abs(P[:,1]-h)+np.hypot(P[:,0],P[:,2])*2)); a=g.uniform(0,6.283); o=np.array([math.cos(a),0,math.sin(a)]); places.append((P[i]+o*rad[i]*.8,unit(o+[0,.45,0]),unit(np.array([0,1.,0])-o*.3),g.uniform(.45,.8),int(g.integers(4)),o,1.))
    def frame(d,up): x=unit(np.cross(d,up)); return x,d,np.cross(x,d)       # picture: right, up, towards the viewer
    def cell(kind_,k): return (k*.25+.002,(k+1)*.25-.002,.502,.998) if kind_=='t' else (k*.25+.002,(k+1)*.25-.002,.002,.248) if kind_=='b' else (k*.125+.002,(k+1)*.125-.002,.252,.498)
    def card(l,o,d,up,wide,high,c,out,segs,bow):
        x,y,z=frame(d,up); u0,u1,v0,v1=c; p=[];nn=[];uv=[]; q=np.array(o,float); e=y.copy(); mm=.62
        for i in range(segs+1):
            v=i/segs; zz=np.cross(x,e); nr_=unit(zz*mm+out*(1-mm))
            for j in (0,1): p.append(q+x*(j-.5)*wide-zz*abs(.18)*wide*0); nn.append(nr_); uv.append((u0+(u1-u0)*j,v0+(v1-v0)*v))
            q=q+e*high/segs; e=unit(e+np.array([0,-bow/segs,0]))
        t=[[2*i+a for a in tr] for i in range(segs) for tr in ((0,1,2),(1,3,2))]; leaf[l].add(p,nn,uv,t)
    if places:
        every=[]
        # close: every leaf by itself, folded along its middle
        for num,(o,d,up,sc,k,out,_) in enumerate(places):
            x,y,z=frame(d,up); B=np.stack([x,y,z]); lv,sm=T[k]
            for b,e,w,sz,i in lv:
                c=cell('l',i%8); b2=o+(b*sc)@B; e2=e@B; w2=w@B; nz=np.cross(w2,e2); 
                if nz@z<0: w2=-w2; nz=-nz
                every.append((b2,w2,e2,num,np.sign(up@np.cross(w2,e2)) or 1,out,sz*sc,i%8)); h=sz*sc; ww=h*(.52 if fam in('horn',) else .62 if fam=='beech' else .66 if fam=='alder' else 1.0)*.5; up_=nz*ww*.30; tipd=np.array([0,-.10*h,0]); um=(c[0]+c[1])/2; nl=unit(nz*.8+out*.35); nr1=unit(nl-w2*.22); nr2=unit(nl+w2*.22)
                
                if num%2 and len(places)>400: leaf[0].add([b2-w2*ww,b2+w2*ww,b2+e2*h-w2*ww+tipd,b2+e2*h+w2*ww+tipd],[nl]*4,[(c[0],c[2]),(c[1],c[2]),(c[0],c[3]),(c[1],c[3])],[[0,1,2],[1,3,2]]); continue
                p=[b2-w2*ww+up_,b2,b2+w2*ww+up_,b2+e2*h-w2*ww+up_+tipd,b2+e2*h+tipd,b2+e2*h+w2*ww+up_+tipd]; leaf[0].add(p,[unit(nl+w2*.22),nl,unit(nl-w2*.22)]*2,[(c[0],c[2]),(um,c[2]),(c[1],c[2]),(c[0],c[3]),(um,c[3]),(c[1],c[3])],[[0,1,3],[1,4,3],[1,2,4],[2,5,4]])
            for ln,r in sm: wood[0].tube([o+(np.array(q)*sc)@B for q in (ln[0],ln[len(ln)//2],ln[-1])],[r*sc,r*.8*sc,r*.4*sc],3)
        # further off: real leaves too, never a picture of a twig. Fewer of them, each larger by as much, and every level keeps leaves of the one before.
        q=np.random.default_rng(seed+5000); pick=q.permutation(len(every)); B=np.array([x[0] for x in every]); W=np.array([x[1] for x in every]); E=np.array([x[2] for x in every]); O=np.array([x[5] for x in every]); H_=np.array([x[6] for x in every]); C=np.array([cell('l',x[7]) for x in every])
        NZ=np.cross(W,E); flip=np.sign((NZ*(O*.5+[0,1.,0])).sum(1)); W=W*flip[:,None]; NZ=NZ*flip[:,None]; aspect=.52 if fam=='horn' else .62 if fam=='beech' else .66 if fam=='alder' else 1.0
        for l,share,most in ((1,.50,22000),(2,.17,7500),(3,.06,2700)):
            n_=min(int(len(every)*share),int(most*(2.2 if roots else 1))); k=pick[:n_]; s=(len(every)/n_)**.5*(1.0 if l==1 else .97); b,w_,e,nz,o,h,c=B[k],W[k],E[k],NZ[k],O[k],(H_[k]*s)[:,None],C[k]; ww=h*aspect*.5; b=b-e*(h-H_[k][:,None])*.5; um=(c[:,0]+c[:,1])/2; nl=unit(nz*.8+o*.35); rise=nz*ww*.30; tip=np.array([0,-.10,0])*h
            if l==1:       # the whole outline
                P_=np.stack([b-w_*ww,b+w_*ww,b+e*h-w_*ww+tip,b+e*h+w_*ww+tip],1); U=np.stack([c[:,[0,2]],c[:,[1,2]],c[:,[0,3]],c[:,[1,3]]],1); nn=np.stack([nl+w_*.22,nl-w_*.22]*2,1); tr=np.array([[0,1,2],[1,3,2]])
            else:          # a folded lozenge as large as the leaf
                k2=1.12; P_=np.stack([b,b+e*h*.48-w_*ww*k2+rise,b+e*h*.48+w_*ww*k2+rise,b+e*h+tip],1); vm=c[:,2]*.52+c[:,3]*.48; U=np.stack([np.c_[um,c[:,2]*.88+c[:,3]*.12],np.c_[c[:,0]*.9+c[:,1]*.1,vm],np.c_[c[:,0]*.1+c[:,1]*.9,vm],np.c_[um,c[:,2]*.06+c[:,3]*.94]],1); nn=np.stack([nl,nl+w_*.22,nl-w_*.22,nl],1); tr=np.array([[0,2,3],[0,3,1]])
            leaf[l].add(P_.reshape(-1,3),unit(nn).reshape(-1,3),U.reshape(-1,2),(tr[None]+np.arange(n_)[:,None,None]*4).reshape(-1,3))
        # the stem of every shoot, so that leaves hang from something
        for o,d,up,sc,k,out,_ in places:
            x,y,z=frame(d,up); B3=np.stack([x,y,z]); ln,r=T[k][1][-1]; wood[1].tube([o+(np.array(v)*sc)@B3 for v in (ln[0],ln[-1])],[r*sc*1.1,r*.5*sc],3)
    return wood,leaf,len(places),line
#       name, family, dict
K=[('Hornbeam_A','horn',dict(seed=11,H=12.5,base=1.7,Rc=3.9,R=.135,N=4311,lobes=9,fork=.45,dead=.07,broken=2)),
('Hornbeam_B','beech',dict(seed=12,H=14.2,base=2.6,Rc=4.3,R=.19,N=4598,lobes=8,fork=.30,dead=.05,broken=2)),
('Alnus_v5','alder',dict(seed=13,H=13.4,base=2.1,Rc=3.5,R=.17,N=3736,lobes=11,fork=.7,dead=.09,broken=2)),
('Alnus_v4','alder',dict(seed=14,H=11.6,base=1.4,Rc=3.8,R=.155,N=3736,lobes=7,fork=.38,dead=.16,broken=3)),
('Acer_v3_green','maple',dict(seed=15,H=9.2,base=1.8,Rc=3.1,R=.10,N=2875,lobes=7,fork=.35,dead=.04,broken=1)),
('Acer_v9_autumn','gold',dict(seed=16,H=8.4,base=1.5,Rc=2.9,R=.095,N=2442,lobes=6,fork=.3,dead=.06,broken=1,leafy=.85)),
('Acer_v10_autumn','gold',dict(seed=17,H=9.8,base=1.9,Rc=2.7,R=.105,N=2442,lobes=8,fork=.5,dead=.10,broken=2,leafy=.8)),
('Hornbeam_A_Tall','horn',dict(seed=21,H=22.0,base=9.0,Rc=3.7,R=.165,N=3736,lobes=9,fork=.45,dead=.10,broken=3)),
('Hornbeam_B_Tall','beech',dict(seed=22,H=23.5,base=10.5,Rc=4.2,R=.205,N=4023,lobes=8,fork=.25,dead=.07,broken=3)),
('Alnus_v5_Tall','alder',dict(seed=23,H=22.5,base=9.5,Rc=3.3,R=.195,N=3450,lobes=11,fork=.7,dead=.12,broken=3)),
('Alnus_v4_Tall','alder',dict(seed=24,H=20.0,base=8.0,Rc=3.8,R=.18,N=3450,lobes=7,fork=.4,dead=.20,broken=4)),
('Acer_v3_green_Tall','maple',dict(seed=25,H=15.0,base=5.8,Rc=3.1,R=.12,N=2731,lobes=7,fork=.4,dead=.08,broken=2)),
('Acer_v9_autumn_Tall','gold',dict(seed=26,H=14.2,base=5.4,Rc=2.8,R=.115,N=2298,lobes=7,fork=.5,dead=.08,broken=2,leafy=.85)),
('Acer_v10_autumn_Tall','gold',dict(seed=27,H=16.4,base=7.0,Rc=3.0,R=.125,N=2298,lobes=6,fork=.3,dead=.12,broken=2,leafy=.8)),
('Dead_Alnus_v5_Tall','alder',dict(seed=31,H=19.5,base=7.5,Rc=3.0,R=.195,N=2011,D=.34,lobes=7,fork=.6,dead=1,broken=9,bare=True)),
('Dead_Alnus_v4_Tall','alder',dict(seed=32,H=14.5,base=5.5,Rc=3.2,R=.21,N=630,D=.34,lobes=5,fork=.8,dead=1,broken=14,bare=True)),
('Hornbeam_C','beech',dict(seed=18,H=10.6,base=1.2,Rc=4.4,R=.17,N=4023,lobes=6,fork=.18,dead=.12,broken=3,flat=.8)),
('Alnus_v6','alder',dict(seed=19,H=14.8,base=3.4,Rc=2.9,R=.15,N=2875,lobes=8,fork=.85,dead=.22,broken=4,leafy=.85)),
('Hornbeam_C_Tall','horn',dict(seed=28,H=20.5,base=8.6,Rc=4.5,R=.20,N=3736,lobes=6,fork=.15,dead=.14,broken=4,flat=.85)),
('Alnus_v6_Tall','alder',dict(seed=29,H=24.5,base=12.5,Rc=2.8,R=.175,N=2731,lobes=7,fork=.8,dead=.18,broken=4,leafy=.9)),
('Bush_A','horn',dict(seed=41,H=3.2,base=.5,Rc=1.7,R=.03,N=630,D=.17,stems=8,lobes=8,dead=.10,broken=1,kind='bush',tw=.85)),
('Bush_B','alder',dict(seed=42,H=2.2,base=.3,Rc=1.5,R=.03,N=495,D=.16,stems=9,lobes=7,dead=.14,broken=2,kind='bush',tw=.75)),
('Bush_C','beech',dict(seed=43,H=4.2,base=1.0,Rc=1.25,R=.028,N=390,D=.20,stems=3,lobes=6,dead=.08,broken=1,kind='bush',tw=.85))]
# The old ones and the starved poles between them (trees.py giants.bin old)
OLD=[('Hornbeam_Old_A','beech',dict(seed=61,H=27.,base=6.5,Rc=9.0,R=.62,N=17000,D=.30,tw=1.0,lobes=15,fork=.22,dead=.10,broken=6,crook=1.0,roots=11)),
('Hornbeam_Old_B','horn',dict(seed=62,H=19.,base=3.0,Rc=9.5,R=.74,N=17000,D=.30,lobes=14,fork=.10,dead=.16,broken=8,flat=.8,crook=1.3,roots=13)),
('Alnus_Old_A','alder',dict(seed=63,H=25.,base=8.0,Rc=7.0,R=.50,N=13000,D=.30,lobes=13,fork=.35,dead=.20,broken=8,crook=1.2,roots=10)),
('Acer_Old_A','maple',dict(seed=64,H=21.,base=4.2,Rc=8.2,R=.56,N=12000,D=.30,lobes=13,fork=.18,dead=.10,broken=5,crook=1.1,roots=12)),
('Hornbeam_Slim_Tall','horn',dict(seed=65,H=15.5,base=8.5,Rc=1.9,R=.062,N=1500,lobes=6,fork=.6,dead=.12,broken=2,crook=2.0)),
('Alnus_Slim_Tall','alder',dict(seed=66,H=18.,base=10.5,Rc=2.1,R=.080,N=1600,lobes=6,fork=.7,dead=.18,broken=3,crook=1.9))]
if len(sys.argv)>2 and sys.argv[2]=='old': K=OLD
def run(k):
    w,l,n,sk=tree(fam=k[1],**k[2]); return k,[m.get() for m in w],[m.get() for m in l],n,sk
if __name__=='__main__':
    from concurrent.futures import ProcessPoolExecutor
    with ProcessPoolExecutor(8) as ex, open(sys.argv[1],'wb') as f:
        f.write(struct.pack('<i',len(K)))
        for k,w,l,n,line in ex.map(run,K):
            for x in (k[0],k[1]): b=x.encode(); f.write(struct.pack('<i',len(b))+b)
            d=k[2]; f.write(struct.pack('<ffff',d['H'],d['Rc'],d['base'],d['R'])+struct.pack('<i',len(line))+line.astype('<f4').tobytes())
            for i in range(4):
                for p,nn,u,t in (w[i],l[i]): f.write(struct.pack('<ii',len(p),len(t))+p.astype('<f4').tobytes()+nn.astype('<f4').tobytes()+u.astype('<f4').tobytes()+t.astype('<i4').tobytes())
            print(k[0],'twigs',n,[(len(a[3]),len(b[3])) for a,b in zip(w,l)],'top %.1f wide %.1f'%(w[0][0][:,1].max(),np.abs(w[0][0][:,[0,2]]).max()),flush=True)
