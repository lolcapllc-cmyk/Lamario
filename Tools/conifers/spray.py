# Blender: four spruce sprays, every needle modelled, photographed straight from above.
import bpy, numpy as np, math, sys
out=sys.argv[sys.argv.index('--')+1]
bpy.ops.wm.read_factory_settings(use_empty=True)
rng=np.random.default_rng(11)
V=[];F=[];C=[]
def needle(p,d,up,L,w,col):
    s=np.cross(d,up); s/=np.linalg.norm(s)+1e-9; n=np.cross(s,d); b=len(V)
    q=p+d*L*0.55+n*L*0.04; e=p+d*L-n*L*0.05
    V.extend([p-s*w*.35,p+s*w*.35,p+n*w*.45, q-s*w*.5,q+s*w*.5,q+n*w*.5, e])
    F.extend([(b,b+3,b+5),(b,b+5,b+2),(b+2,b+5,b+4),(b+2,b+4,b+1),(b+3,b+6,b+5),(b+5,b+6,b+4)]); C.extend([col]*7)
def twig(p0,d0,L,r,level,age,tone):
    n=max(3,int(L/0.004)); d=d0/np.linalg.norm(d0); p=p0.copy(); up=np.array([0,0,1.0]); step=L/n; ring=None
    bend=rng.normal(0,0.35)*(level>0); droop=-0.25*L*(level>0)
    for i in range(n+1):
        t=i/n; rr=r*(1-0.75*t)+0.0006
        s=np.cross(d,up); s/=np.linalg.norm(s); u=np.cross(s,d); b=len(V)
        for k in range(5):
            a=k*2*math.pi/5; V.append(p+(s*math.cos(a)+u*math.sin(a))*rr); C.append((0.115*tone,0.066*tone,0.034*tone))
        if ring is not None:
            for k in range(5): F.append((ring+k,ring+(k+1)%5,b+(k+1)%5)); F.append((ring+k,b+(k+1)%5,b+k))
        ring=b
        dens=3 if level==0 else 4
        for _ in range(dens):
            if level==0 and t<0.10 and rng.random()<0.6: continue
            a=rng.uniform(0,2*math.pi)
            # needles stand round the twig, parted below, brushed forward
            side=s*math.cos(a)+u*(math.sin(a)*0.75+0.18)
            f=0.75+0.5*t+rng.normal(0,.12); nd=d*f+side; nd/=np.linalg.norm(nd)
            young=np.clip((t-0.72)*3.2,0,1)*(1 if level else .8)
            g=np.array([0.030,0.066,0.020])*(1-young)+np.array([0.078,0.128,0.030])*young
            g=g*tone*rng.uniform(.65,1.35)
            if rng.random()<0.018: g=np.array([0.17,0.085,0.03])
            LN=rng.uniform(.013,.019)*(1-.35*max(0,t-.85)/.15)
            needle(p+side*rr*.8,nd,up if abs(nd[2])<.9 else s,LN,rng.uniform(.0014,.0019),tuple(g))
        d=d+s*bend*step*1.2+np.array([0,0,droop*step]); d/=np.linalg.norm(d); p=p+d*step
def spray(cx,cy,seed):
    L=0.86; base=np.array([cx,cy-L/2,0.0]); ax=np.array([rng.normal(0,.03),1,0.0]); tone=rng.uniform(.9,1.1)
    twig(base,ax,L,.0036,0,0,tone)
    # Shoots stand off the twig in two uneven rows with air between them; the longer ones carry shoots of their own.
    for side in (-1,1):
        y=rng.uniform(.04,.08)
        while y<L-.05:
            t=y/L; reach=(0.32*math.sin(math.pi*min(1,(t*.9+.18)))**.8*(1-t*.55))*rng.choice([.35,.7,.9,1,1.12],p=[.12,.2,.28,.25,.15])
            a=math.radians(rng.normal(56,7)-16*t); dd=np.array([side*math.sin(a),math.cos(a),rng.normal(0,.16)]); o=base+np.array([ax[0]*y,y,0]); twig(o,dd,max(reach,.045),.0019,1,0,tone*rng.uniform(.82,1.14))
            m=.06
            while reach>.15 and m<reach-.05:
                q=1 if rng.random()<.5 else -1; b=a+q*side*math.radians(rng.uniform(34,52)); twig(o+dd*m,np.array([side*math.sin(b),math.cos(b),rng.normal(0,.16)]),rng.uniform(.04,.11)*(1-m/reach*.5),.0011,2,0,tone*rng.uniform(.82,1.14)); m+=rng.uniform(.035,.075)
            y+=rng.uniform(.030,.054)
def bare(cx,cy):
    # A branch that died in the shade years ago: grey, brittle, forked, hung with lichen.
    def go(p,d,L,r,lv):
        n=max(4,int(L/.018)); ring=None; up=np.array([0,0,1.]); start=p.copy()
        for i in range(n+1):
            t=i/n; rr=r*(1-.8*t)+.0007; s=np.cross(d,up); s/=np.linalg.norm(s); u=np.cross(s,d); b=len(V); g=rng.uniform(.6,1.2)
            for k in range(5): a=k*2*math.pi/5; V.append(p+(s*math.cos(a)+u*math.sin(a))*rr); C.append((.105*g,.092*g,.074*g))
            if ring is not None:
                for k in range(5): F.append((ring+k,ring+(k+1)%5,b+(k+1)%5)); F.append((ring+k,b+(k+1)%5,b+k))
            ring=b
            if lv<3 and i>1 and rng.random()<(.36,.30,.22)[lv]:
                q=rng.choice([-1,1]); a=math.radians(rng.uniform(32,68)); e=np.array([d[0]*math.cos(a)+q*d[1]*math.sin(a),-q*d[0]*math.sin(a)+d[1]*math.cos(a),rng.normal(0,.2)]); go(p.copy(),e/np.linalg.norm(e),L*(1-t*.7)*rng.uniform(.14,.32),rr*.55,lv+1)
            if rng.random()<.16:
                l=rng.uniform(.008,.035); q=rng.normal(0,.010,2)
                for j in range(5): w=rng.normal(0,.007,2); b2=len(V); V.extend([p+np.array([-.0008,0,.003]),p+np.array([.0008,0,.003]),p+np.array([q[0]+w[0],-l*rng.uniform(.4,1)+w[1],.004])]); C.extend([(.135,.150,.095)]*3); F.append((b2,b2+1,b2+2))
            d=d+np.array([rng.normal(0,.05)-.9*(p[0]-cx)*(lv==0)*.4,rng.normal(0,.03),rng.normal(0,.05)]); d/=np.linalg.norm(d); p=p+d*L/n
    go(np.array([cx,cy-.45,0.]),np.array([0,1,0.]),.88,.0062,0)
for i in range(3): spray(i*.5-.75,-.5,i)
VS=len(V); bare(.75,-.5)
# four whole branches, 2.5 m long, built of the sprays: seen from a distance
VA=np.array(V); FA=F[:]; CA=np.array(C); own=[]; cx=VA[:,0]
sprays=[]
for i in range(3):
    k=np.nonzero((np.abs(cx-(i*.5-.75))<.25)&(np.arange(len(VA))<VS))[0]; m=-np.ones(len(VA),int); m[k]=np.arange(len(k)); fs=[tuple(m[list(f)]) for f in FA if m[f[0]]>=0 and min(m[list(f)])>=0]
    q=VA[k]-np.array([i*.5-.75,-.93,0]); sprays.append((q,fs,CA[k]))
V=[VA]; C=[CA]; n0=len(VA); K=1/2.7
def place(o,a,sc,z,tilt):
    global n0
    q,fs,c=sprays[int(rng.integers(3))]; q=q*sc*K*np.array([.62,1,1]); ct,st=math.cos(tilt),math.sin(tilt); q=np.c_[q[:,0]*ct+q[:,2]*st,q[:,1],q[:,2]*ct-q[:,0]*st]
    if rng.random()<.5: q=q*np.array([-1,1,1]); fs=[f[::-1] for f in fs]
    ca,sa=math.cos(a),math.sin(a); V.append(np.c_[q[:,0]*ca+q[:,1]*sa,-q[:,0]*sa+q[:,1]*ca,q[:,2]]+np.array([o[0],o[1],z])); C.append(c*rng.uniform(.45,1.15)); F.extend([tuple(x+n0 for x in f) for f in fs]); n0+=len(q)
# Two of them from above, flat and lacy; two from the side: a limb that sags and lifts its tip, with a curtain of twigs hanging from it (to the right).
def limb(pts,w):
    global n0
    b=n0; q=[]; 
    for j,(x,y) in enumerate(pts): r=w*(1-.75*j/(len(pts)-1)); q+= [[x-r,y,-.02],[x+r,y,-.02]]
    V.append(np.array(q)); C.append(np.array([[.09,.065,.045]]*len(q))); F.extend([(b+2*j,b+2*j+1,b+2*j+3,b+2*j+2) for j in range(len(pts)-1)]); n0+=len(q)
for i in range(2):
    ox=i*.5-.75; y=.05; side=1; L=.90; limb([(ox,.03),(ox,.5),(ox,.03+L*.9)],.0032)
    while y<L-.18:
        t=y/L; reach=(.66 if t>.1 else .45)*(1-t*.5)*rng.uniform(.40,1.12)
        place((ox,.03+y),side*math.radians(rng.uniform(34,70)-18*t),reach,rng.uniform(-.02,.02),rng.normal(0,.5)); side=-side; y+=rng.uniform(.017,.034)
    place((ox,.03+L-.30),0,.75,.01,.2)
for i in range(2,4):
    ox=i*.5-.75-.10; L=.90; bow=lambda t:.035*math.sin(t*3.6+i)-.01
    limb([(ox+bow(t),.03+L*t) for t in np.linspace(0,.96,12)],.0042); y=.06
    while y<L-.10:
        t=y/L; o=(ox+bow(t),.03+y); k=rng.random()
        # long hanging twigs beside short ones, gaps between the bunches
        reach=(.85*math.sin(math.pi*min(1,t*.72+.22))**.7)*rng.choice([.30,.55,.8,1.0],p=[.25,.3,.27,.18]); place(o,math.radians(rng.normal(82,11)-20*t),max(.18,reach),rng.uniform(-.02,.02),rng.normal(0,1.0))
        if k<.42: place(o,-math.radians(rng.uniform(28,62)),rng.uniform(.14,.34),.01,rng.normal(0,.8))
        y+=rng.uniform(.010,.019) if rng.random()<.86 else rng.uniform(.035,.06)
    place((ox+bow(.72),.03+L-.27),0,.68,.01,.6)
V=np.concatenate(V).tolist(); C=np.concatenate(C).tolist()
V=np.array(V);print('needles+twigs verts',len(V),'faces',len(F))
me=bpy.data.meshes.new('s'); me.from_pydata(V.tolist(),[],F)
at=me.attributes.new('col','FLOAT_COLOR','POINT'); at.data.foreach_set('color',np.c_[np.array(C),np.ones(len(C))].astype(np.float32).ravel())
ob=bpy.data.objects.new('s',me); sc=bpy.context.scene; sc.collection.objects.link(ob)
cam=bpy.data.cameras.new('c'); cam.type='ORTHO'; cam.ortho_scale=2.0; co=bpy.data.objects.new('c',cam); co.location=(0,0,2); sc.collection.objects.link(co); sc.camera=co
sc.render.engine='CYCLES'; sc.cycles.samples=12; sc.cycles.max_bounces=2; sc.cycles.use_denoising=False
try:
    pr=bpy.context.preferences.addons['cycles'].preferences; pr.compute_device_type='OPTIX'; pr.get_devices(); [setattr(x,'use',True) for x in pr.devices]; sc.cycles.device='GPU'
except Exception as e: print('cpu',e)
sc.render.film_transparent=True; sc.render.resolution_x=4096; sc.render.resolution_y=4096; sc.render.filepath=out
sc.view_settings.view_transform='Raw'; sc.render.image_settings.file_format='PNG'; sc.render.image_settings.color_mode='RGBA'; sc.render.image_settings.color_depth='16'
sc.world=bpy.data.worlds.new('w')
def mat(kind):
    m=bpy.data.materials.new(kind); m.use_nodes=True; nt=m.node_tree; nt.nodes.clear(); o=nt.nodes.new('ShaderNodeOutputMaterial'); e=nt.nodes.new('ShaderNodeEmission'); nt.links.new(e.outputs[0],o.inputs[0])
    if kind=='color': a=nt.nodes.new('ShaderNodeAttribute'); a.attribute_name='col'; nt.links.new(a.outputs['Color'],e.inputs[0])
    if kind=='normal':
        g=nt.nodes.new('ShaderNodeNewGeometry'); v=nt.nodes.new('ShaderNodeVectorMath'); v.operation='MULTIPLY_ADD'; v.inputs[1].default_value=(.5,.5,.5); v.inputs[2].default_value=(.5,.5,.5); nt.links.new(g.outputs['Normal'],v.inputs[0]); nt.links.new(v.outputs[0],e.inputs[0])
    if kind=='ao':
        a=nt.nodes.new('ShaderNodeAmbientOcclusion'); a.inputs['Distance'].default_value=.03; nt.links.new(a.outputs['Color'],e.inputs[0])
    return m
for k in ('color','normal','ao'):
    me.materials.clear(); me.materials.append(mat(k)); sc.render.filepath=out+'/'+k+'.png'; bpy.ops.render.render(write_still=True); print('done',k)
