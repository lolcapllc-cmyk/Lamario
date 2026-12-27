# Grows six spruces and writes them for LamarioConifers.cs: python trees.py out.bin
import numpy as np, math, struct, sys
def rot(v,ax,a): return v*math.cos(a)+np.cross(ax,v)*math.sin(a)+ax*np.dot(ax,v)*(1-math.cos(a))
def nrm(v): return v/(np.linalg.norm(v)+1e-12)
class M:
    def __init__(s): s.p=[];s.n=[];s.u=[];s.t=[]
    def tube(s,pts,rad,sides,round_=1.0):
        b=len(s.p); L=0; k=sides+1; ref=np.array([1,0,0.]) if abs(nrm(pts[-1]-pts[0])[0])<.8 else np.array([0,0,1.])
        for i,(q,r) in enumerate(zip(pts,rad)):
            d=nrm(pts[min(i+1,len(pts)-1)]-pts[max(i-1,0)]); a=nrm(np.cross(ref,d)); c=np.cross(d,a)
            if i: L+=np.linalg.norm(q-pts[i-1])
            for j in range(k):
                w=j/sides*2*math.pi; o=a*math.cos(w)+c*math.sin(w); s.p.append(q+o*(r(w) if callable(r) else r)); s.n.append(o); s.u.append((j/sides*round_,L*.8))
            if i:
                for j in range(sides):
                    x=b+(i-1)*k+j; s.t+= [x,x+1,x+k, x+1,x+k+1,x+k]
    def card(s,o,d,up,sc,cell,segs,out,branch=0):
        d=nrm(d); side=nrm(np.cross(d,up)); u0=cell*.25; b=len(s.p); q=o-d*.07*sc; dd=d.copy()
        for i in range(segs+1):
            v=i/segs; nn=nrm(np.cross(side,dd)); nn=nn if nn[1]>0 else -nn; nn=nrm(nn*.72+out*.4); v0=.5*branch+.002
            for j in (0,1): s.p.append(q+side*(j-.5)*.5*sc*(1.15 if branch else .74)); s.n.append(nn); s.u.append((u0+.004+j*.242,v0+v*.496))
            if i:
                x=b+(i-1)*2; s.t+=[x,x+1,x+2,x+1,x+3,x+2]
            q=q+dd*sc/segs; dd=nrm(dd+np.array([0,-(.34 if branch else .8)/segs,0]))
    def write(s,f):
        f.write(struct.pack('<ii',len(s.p),len(s.t)//3)); f.write(np.array(s.p,'<f4').tobytes()+np.array(s.n,'<f4').tobytes()+np.array(s.u,'<f4').tobytes()+np.array(s.t,'<i4').tobytes())
def single(m,o,d,sc,g,out):
    d=nrm(d); a=np.cross(d,out+g.normal(0,.55,3)); s=nrm(a) if np.linalg.norm(a)>1e-3 else nrm(np.cross(d,np.array([1.,.1,0]))); n=np.cross(s,d); n=n if n@out>0 else -n; n=nrm(n*.5+out*.62); c=int(g.integers(4)); u0=c*.25+.004; q=o-d*.01; b=len(m.p); hw=.0375*sc*1.25
    m.p+=[q-s*hw,q+s*hw,q-s*hw+d*.30*sc,q+s*hw+d*.30*sc]; m.n+=[n]*4; m.u+=[(u0,.003),(u0+.242,.003),(u0,.997),(u0+.242,.997)]; m.t+=[b,b+1,b+2,b+1,b+3,b+2]
def cross(m,o,d,sc,g,out):
    """One shoot, round: two pictures of it across each other. The next level gets about half of them, larger, as one picture each."""
    low=getattr(m,'low',None)
    if low is not None and m.dice.random()<low[1]: single(low[0],o,d,sc*low[2],m.dice,out)
    d=nrm(d); a=nrm(np.cross(d,np.array([g.normal(),g.normal(),g.normal()]))); c=int(g.integers(4)); u0=c*.25+.004; q=o-d*.008
    for k in (0,1):
        s=nrm(np.cross(d,a)) if k else a; n=np.cross(s,d); n=n if n@out>0 else -n; n=nrm(n*.5+out*.62); b=len(m.p); hw=.0375*sc
        m.p+=[q-s*hw,q+s*hw,q-s*hw+d*.30*sc,q+s*hw+d*.30*sc]; m.n+=[n]*4; m.u+=[(u0,.003),(u0+.242,.003),(u0,.997),(u0+.242,.997)]; m.t+=[b,b+1,b+2,b+1,b+3,b+2]
def branchlet(m,wood,o,d,L,g,out,sag):
    """A side twig: shoots one after another, younger ones to both sides, the whole bowing under its own weight."""
    p=np.array(o); d=nrm(d); n=max(1,int(round(L/.21))); side=1; pts=[p.copy()]
    for i in range(n):
        sc=.94*g.uniform(.85,1.12)*(1-.25*i/n); cross(m,p,d,sc,g,out); hor=np.cross(d,np.array([0,1.,0])); hor=nrm(hor) if np.linalg.norm(hor)>.05 else np.array([1.,0,0])
        for k in (-1,1):
            if g.random()<.80*(1-.35*i/n): e=nrm(d*.72+hor*k*g.uniform(.45,.85)+np.array([0,g.normal(-.14,.16),0])); cross(m,p+d*g.uniform(.01,.12),e,sc*g.uniform(.45,.88)*(1-.22*i/n),g,out)
        p=p+d*.21*sc/.94; d=nrm(d+np.array([0,-sag,0])+g.normal(0,.05,3)); pts.append(p.copy())
    if n>1: wood.tube([pts[0],pts[len(pts)//2],pts[-1]],[.0042,.003,.0015],3)
def curtain(m,o,d,sc,cell,segs,out,lean):
    """A branch seen from the side: the picture stands upright, twigs down, leaning a little out of the vertical."""
    d=nrm(d); hor=nrm(np.cross(d,np.array([0,1.,0]))); down=nrm(np.cross(hor,d)); down=down if down[1]<0 else -down; down=nrm(down+hor*lean); m.card(o,d,nrm(np.cross(down,d)),sc,cell,segs,out,1)
KEEP=(1,.60); GROW=(1,1.22); SEG=(2,2,1,1)
def tree(seed,H,R,Rc,base,tall):
    g=np.random.default_rng(seed); wood=[M() for _ in range(4)]; leaf=[M() for _ in range(4)]; leaf[0].dice=np.random.default_rng(seed+70); leaf[0].low=(leaf[1],.55,1.42)
    lean=g.normal(0,.012,2); ph=g.uniform(0,6.28,4)
    def axis(h): return np.array([lean[0]*h+.05*math.sin(h*.35+ph[0])*min(1,h/4),h,lean[1]*h+.05*math.sin(h*.29+ph[1])*min(1,h/4)])
    def rad(h): return R*max(1-h/H,0)**.82+.004
    # the foot spreads into five or six roots
    nr=int(g.integers(5,7)); amp=g.uniform(.5,1.1,nr); ang=np.sort(g.uniform(0,6.28,nr))
    def foot(h): 
        k=math.exp(-max(h,0)/(.9*R+.10)); 
        return lambda w:rad(h)*(1+k*(.28+sum(a*.9*math.exp(-((w-x+math.pi)%(2*math.pi)-math.pi)**2/.10) for a,x in zip(amp,ang))*.8))
    for l,(sd,n) in enumerate(((20,34),(12,20),(8,11),(5,7))):
        hs=np.r_[-.35,np.linspace(0,1.6,max(3,n//3)),np.linspace(1.6,H,n)[1:]]; wood[l].tube([axis(h) for h in hs],[foot(h) for h in hs],sd)
    h=base; az=g.uniform(0,6.28); whorl=.42 if tall else .30
    while h<H-.25:
        t=(h-base)/(H-base); nb=int(g.integers(4,7)) if t<.93 else 4; az+=g.uniform(.3,.9)
        for b in range(nb):
            hh=h+g.normal(0,.09)
            if g.random()<.10+.16*(t<.12): continue
            a=az+b*2*math.pi/nb+g.normal(0,.16); L=(Rc*(1-t)**.72*g.uniform(.68,1.12)*(.72+.28*min(1,t/.12)) if tall else Rc*1.12*(1-t)**.92*g.uniform(.74,1.12))+.16
            e0=math.radians(-14+52*t+g.normal(0,6)); hor=np.array([math.cos(a),0,math.sin(a)]); n=6; q=axis(hh)+hor*rad(hh)*.6; P=[q]; D=[]
            for i in range(n):
                s=(i+.5)/n; e=e0-math.radians(26)*math.sin(s*2.4)*(1-t)+math.radians(24)*s**3; d=hor*math.cos(e)+np.array([0,math.sin(e),0]); hor=nrm(rot(hor,np.array([0,1.,0]),g.normal(0,.05))); D.append(d); P.append(P[-1]+d*L/n)
            rb=min(.008+.011*L,rad(hh)*.6); rr=[rb*(1-.85*i/n)+.002 for i in range(n+1)]
            rank=g.random()
            wood[0].tube(P,rr,5); wood[1].tube(P[::2],rr[::2],3)
            if rank<.7: wood[2].tube([P[0],P[3],P[6]],[rr[0]*1.2,rr[3]*1.2,.004],3)
            if rank<.35: wood[3].tube([P[0],P[6]],[rr[0]*1.7,.006],3)
            def at(s): 
                x=min(s*n,n-1e-6); i=int(x); return P[i]+(P[i+1]-P[i])*(x-i),D[i]
            def put(o,d,up,sc):
                k=g.random(); c=int(g.integers(3)); ax=axis(o[1]); out=nrm(np.array([o[0]-ax[0],Rc*.35,o[2]-ax[2]]))
                return
            s=min(.26,.30/L) if t<.75 else .05; gap=.150 if tall else .105; al=0
            while s<.985:
                o,d=at(s); ax=axis(o[1]); out=nrm(np.array([o[0]-ax[0],Rc*.30,o[2]-ax[2]]))
                if al*.24<=(s-.2)*L or t>.8: cross(leaf[0],o,nrm(d+g.normal(0,.06,3)),1.0,g,out); al=(s-.2)*L/.24+1
                for side in (-1,1):
                    if g.random()<.10: continue
                    Lb=(.16+.62*math.sin(math.pi*min(1,.30+.62*s))**1.2)*min(1.,.35+L/2.4)*g.uniform(.55,1.2); w=side*math.radians(g.uniform(48,72)-14*s); dd=nrm(rot(nrm(np.array([d[0],0,d[2]])),np.array([0,1.,0]),w)+np.array([0,d[1]-g.uniform(.05,.55),0])); branchlet(leaf[0],wood[0],o,dd,Lb,g,out,g.uniform(.05,.22))
                s+=gap*g.uniform(.75,1.25)/L
            tipo,tipd=at(.985); cross(leaf[0],tipo,tipd,1.05,g,nrm(np.array([tipd[0],.5,tipd[2]]))); s=2.
            while s<.97:
                for side in (-1,1):
                    if g.random()<.08: continue
                    o,d=at(min(s+g.uniform(0,.03),.98)); w=side*math.radians(g.uniform(46,66)); up=np.array([0,1.,0]); dd=nrm(rot(d,up,w)+np.array([0,g.uniform(-.62,-.05),0])); up=nrm(rot(up,dd,g.normal(0,.42)))
                    put(o,dd,up,min(1.0,(.30+.42*(1-s))*g.uniform(.8,1.15)*(.42+.58*min(1,L/1.5))))
                s+=.066/L
            # the same branch as one or two pictures
            ax=axis(hh); d=nrm(P[n]-P[0]); out=nrm(np.array([d[0],.5,d[2]])); roll=g.normal(0,.35); up=nrm(rot(np.array([0,1.,0]),d,roll)); c=int(g.integers(4)); st=nrm(D[0]*.75+d*.25)
            c=int(g.integers(2)); lea=g.normal(0,.35)
            for l in (2,): leaf[l].card(P[0],st,up,L*1.04,c,(6,5,3)[l],out,1); curtain(leaf[l],P[0],st,L*1.08,2+c,(6,5,3)[l],out,lea)
            # Side branches along both flanks, each with a curtain of its own: they give a spruce its hanging sprays and fill the crown.
            for x,k in ((.14,.50),(.27,.58),(.40,.58),(.53,.52),(.66,.44),(.79,.36)):
                for sd in (-1,1):
                    q=g.random(); o,d0=at(min(x+g.normal(0,.05),.95)); w=sd*math.radians(g.uniform(34,66)); dd=nrm(rot(nrm(np.array([d0[0],0,d0[2]])),np.array([0,1.,0]),w)+np.array([0,d0[1]-g.uniform(.10,.65),0])); uu=nrm(rot(np.array([0,1.,0]),dd,g.normal(0,.5))); ln=max(.35,L*k*g.uniform(.70,1.25)); cc=int(g.integers(2)); hang=g.random()<.62; le=g.normal(0,.45)
                    def side(l,n,z): curtain(leaf[l],o,dd,ln*z,2+cc,n,out,le) if hang else leaf[l].card(o,dd,uu,ln*z,cc,n,out,1)
                    if q<.55: side(2,1,1.15)
            if rank<.94: (curtain(leaf[3],P[0],st,L*1.12,2+c,2,out,lea) if b%2 else leaf[3].card(P[0],st,up,L*1.12,c,2,out,1))
            for sd in (-1,1):
                if g.random()<.7: o,d0=at(g.uniform(.2,.6)); curtain(leaf[3],o,nrm(rot(nrm(np.array([d0[0],0,d0[2]])),np.array([0,1.,0]),sd*.8)+np.array([0,-.3,0])),L*.68,2+int(g.integers(2)),1,out,g.normal(0,.5))
            o,d=at(.86); put(o,d,nrm(np.array([g.normal(0,.3),1,g.normal(0,.3)])),min(.85,.35+.3*L)); 
        h+=whorl*g.uniform(.75,1.25)*(1-.35*t)
    top=axis(H-.45)
    for k in range(9): a=k*2.4; o_=axis(H-.05-k*.09); cross(leaf[0],o_,np.array([math.cos(a)*.55,.8,math.sin(a)*.55])*(k>0)+np.array([0,1.,0])*(k==0),.8,np.random.default_rng(k),nrm(np.array([math.cos(a),.6,math.sin(a)])))
    for l in range(2,4): 
        for a in (0,1.57,.8,2.4): leaf[l].card(top,np.array([0,1.,0])+np.array([math.cos(a),0,math.sin(a)])*.06,np.array([math.cos(a),0,math.sin(a)]),.55,int(a*2)%3,1,np.array([0,1.,0]))
    # Under the living crown: branches that died for want of light, forked and drooping, dense just below it and gone further down.
    if tall:
        for _ in range(46):
            hh=2.2+(base*1.12-2.2)*g.random()**.42; a=g.uniform(0,6.28); L=g.uniform(.5,1.0)*(.55+.75*hh/base); hor=np.array([math.cos(a),0,math.sin(a)]); q=axis(hh)+hor*rad(hh)*.8; e=math.radians(g.normal(-14,10)); d=hor*math.cos(e)+np.array([0,math.sin(e),0]); up=nrm(np.array([g.normal(0,.6),1,g.normal(0,.6)])); k=g.random()
            pts=[q+d*L*x+np.array([0,-.10*L*x*x,0]) for x in (0,.35,.7,1.)]; wood[0].tube(pts,[.007+.006*L,.006+.003*L,.004,.0015],4)
            for _k in range(int(g.integers(3,7))): x=g.uniform(.2,.9); o_=q+d*L*x+np.array([0,-.10*L*x*x,0]); e_=nrm(rot(d,np.array([0,1.,0]),g.choice([-1,1])*g.uniform(.5,1.1))+np.array([0,g.normal(-.1,.25),0])); l_=L*(1-x*.6)*g.uniform(.2,.5); wood[0].tube([o_,o_+e_*l_*.5+g.normal(0,.01,3),o_+e_*l_+np.array([0,-.03,0])],[.0045,.003,.001],3)
            wood[1].tube(pts[::3],[.006+.005*L,.002],3)
            for l in (2,):
                if k<(1,1,.6)[l]: leaf[l].card(q,d,up,L,3,(3,2,1)[l],hor)
        for _ in range(14):
            hh=g.uniform(1.2,base*.8); a=g.uniform(0,6.28); hor=np.array([math.cos(a),0,math.sin(a)]); q=axis(hh)+hor*rad(hh)*.85; r=g.uniform(.008,.016); wood[0].tube([q,q+hor*g.uniform(.03,.09)+np.array([0,g.uniform(-.02,.01),0])],[r,r*.8],5)
    return wood,leaf
kinds=[('Fir_A',3,11.0,.135,2.15,.55,0),('Fir_A_Tall',4,24.5,.20,2.9,8.2,1),('Fir_B',5,14.0,.17,2.45,.9,0),('Fir_B_Tall',6,28.0,.245,3.2,9.6,1),('Fir_C',7,8.2,.10,1.8,.35,0),('Fir_C_Tall',8,31.0,.285,3.5,10.4,1)]
with open(sys.argv[1],'wb') as f:
    f.write(struct.pack('<i',len(kinds)))
    for name,seed,H,R,Rc,base,tall in kinds:
        w,l=tree(seed,H,R,Rc,base,tall); nb=name.encode(); f.write(struct.pack('<i',len(nb))+nb+struct.pack('<ffff',H,Rc,base,R))
        for i in range(4): w[i].write(f); l[i].write(f)
        print(name,[(len(w[i].t)//3,len(l[i].t)//3) for i in range(4)])
