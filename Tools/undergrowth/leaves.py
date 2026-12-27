# Blender: fern fronds and the leaves of the woodland floor, every leaflet modelled, photographed from straight above.
# Picture 4096 x 2048: three fronds (1024 x 2048 each: fresh, broad, last year's), then eight leaves (512 x 512).
import bpy, numpy as np, math, sys
out=sys.argv[sys.argv.index('--')+1]; bpy.ops.wm.read_factory_settings(use_empty=True); g=np.random.default_rng(5)
V=[];F=[];C=[];n0=0
def add(p,f,c):
    global n0
    V.append(np.asarray(p,float)); F.append(np.asarray(f,int)+n0); C.append(np.asarray(c,float)); n0+=len(p)
def grid(a,b): i=np.arange(a-1)[:,None]*b+np.arange(b-1)[None]; i=i.ravel(); return np.c_[i,i+1,i+b+1,i+b]
def tube(pts,r,col,k=6):
    pts=np.asarray(pts,float); n=len(pts); d=np.gradient(pts,axis=0); d/=np.linalg.norm(d,axis=1)[:,None]+1e-9; s=np.cross(d,[0,0,1.]); s/=np.linalg.norm(s,axis=1)[:,None]+1e-9; u=np.cross(s,d); a=np.linspace(0,2*np.pi,k)
    p=(pts[:,None]+(s[:,None]*np.cos(a)[None,:,None]+u[:,None]*np.sin(a)[None,:,None])*np.asarray(r)[:,None,None]).reshape(-1,3); add(p,grid(n,k),np.tile(col,(len(p),1)))
# ---- fronds
U,W=np.meshgrid(np.linspace(0,1,13),np.linspace(-1,1,7),indexing='ij'); GF=grid(13,7)
def pinnule(o,ax,side,L,w,z0,col,curl,dead):
    prof=np.clip(1-np.abs(2*U*.98-.86)**3.2,0,1)**.55*(1-.30*U); tooth=1+.16*np.where(np.arange(13)%2==0,1,-1)[:,None]*(np.abs(W)>.95)*(U>.1)*(U<.97)
    x=U*L; y=W*w*prof*tooth+x*x/L*.10; vein=np.exp(-(W/.10)**2)+.55*np.exp(-((((U*6+np.abs(W)*1.1)%1)-.5)/.14)**2)*(np.abs(W)<.9)
    z=z0-curl*w*W*W*1.2+w*.10*vein-L*U*U*curl*.35+(g.normal(0,.18,U.shape)*w if dead else 0)
    p=np.stack([o[0]+ax[0]*x+side[0]*y,o[1]+ax[1]*x+side[1]*y,z],-1).reshape(-1,3); c=np.asarray(col)*(1+.30*vein-.10*np.abs(W))[...,None]*(1-.10*U)[...,None]; add(p,GF,c.reshape(-1,3))
def frond(cx,n,broad,dead,sx=1.5):
    L=1.92; y0=-.97; bend=g.normal(0,.03); tone=np.array([.20,.115,.050]) if dead else np.array([.062,.118,.026])
    R=lambda t:np.array([cx+bend*math.sin(t*2.6),y0+L*t]); ts=np.linspace(0,1,60); tube([(*R(t),.012) for t in ts],[.0095*(1-.86*t)+.0012 for t in ts],(.16,.12,.05) if not dead else (.13,.075,.035))
    for i in range(n):
        t=.145+.85*(i+.5)/n; gap=L*.85/n
        for sd in (-1,1):
            tt=t+(sd*.18+g.normal(0,.05))*gap/L; s=(tt-.145)/.855; ln=broad*L*(math.sin(math.pi*min(1,(s*.80+.20)))**.75)*(1-s**2.4)*g.uniform(.95,1.05)+.012
            if dead and g.random()<.16: continue
            if g.random()<.02: ln*=.5
            a=math.radians(80-26*s+g.normal(0,2.4)); hz=g.normal(0,.010)+(.004 if (i%2) else 0); m=max(4,int(ln/(gap*.235))); shade=g.uniform(.84,1.14); o=R(tt); cur=g.normal(-.10,.05)
            def P(q): aa=a-cur*q*1.6; return o+np.array([sd*math.sin(aa)*sx,math.cos(aa)])*ln*q
            tube([(*P(q),hz+.004-.02*q*q) for q in np.linspace(0,1,9)],[.0032*(1-.8*q)+.0006 for q in np.linspace(0,1,9)],tone*1.55,5)
            for j in range(m):
                q=(j+.6)/m; pt=P(q); dv=P(min(q+.03,1))-pt if q<.97 else pt-P(q-.03); dv/=np.linalg.norm(dv); ll=gap*.62*(1-q)**.42*g.uniform(.9,1.08)*(1.12 if q<.12 else 1)+.0035; ww=ln/m*.50*sx**.5
                for e in (-1,1):
                    nrm=np.array([-dv[1],dv[0]])*e; ax=nrm*.93+dv*.36; ax/=np.linalg.norm(ax); yl=np.clip((q-.55)*.5,0,.3)*(g.random()<.5)
                    c=tone*shade*g.uniform(.86,1.14)*(1-yl)+np.array([.105,.150,.034])*yl*(0 if dead else 1); 
                    if not dead and g.random()<.006: c=np.array([.17,.10,.03])
                    pinnule(pt,ax,dv*1.0,ll,ww,hz-.02*q*q+g.normal(0,.0015),c,g.uniform(.25,.6)*(2.2 if dead else 1),dead)
frond(-1.5,32,.140,False); frond(-.5,27,.148,False); frond(.5,28,.138,True)
# ---- leaves
def blade(o,ang,L,w,col,serr,nv,tip,z0=0,base=.12,cup=.18,vein=.5,heart=0.,wav=.0):
    a,b=57,25; u,v=np.meshgrid(np.linspace(0,1,a),np.linspace(-1,1,b),indexing='ij'); prof=np.sin(np.pi*np.clip(u,0,1)**tip)**.80; prof=np.maximum(prof,0)*(1+serr*((u*nv*2.6)%1-.45)*(np.abs(v)>.9)*(u>.06)*(u<.97))
    if heart: prof=np.clip(u/.93,0,1)**.62*np.clip((1.0-u)/.16+.16*0,0,1)**.5
    x=u*L; 
    if heart: x=x-heart*L*np.exp(-(v/.42)**2)*u**6
    y=v*w*prof; k=(u-np.abs(v)*prof*w/L*.75)*nv; sec=np.exp(-(((k%1)-.5)/.085)**2)*(np.abs(v)<.93)*(u<.95); mid=np.exp(-(v*prof/.045)**2); cross=np.exp(-((((k*1.0+np.abs(v)*9)%1)-.5)/.13)**2)*.25
    z=z0+w*(cup*v*v*prof-.055*sec-.10*mid+.05*np.sin(k*2*np.pi)*np.abs(v))+wav*w*np.sin(u*9+v*2)*np.abs(v); ca,sa=math.sin(ang),math.cos(ang)
    p=np.stack([o[0]+x*ca+y*sa,o[1]+x*sa-y*ca,z],-1).reshape(-1,3); q=np.clip(vein*(sec*.8+mid*1.3+cross*.4),0,1)[...,None]; blot=(1+.10*np.sin(u*7+v*3+g.uniform(0,6))*np.sin(v*5+g.uniform(0,6)))[...,None]
    c=(np.asarray(col)*blot*(1-q)+(np.asarray(col)*1.7+np.array([.03,.035,.012]))*q); brown=(g.random((a,b))<.004)[...,None]; add(p,grid(a,b),np.where(brown,[.14,.08,.03],c).reshape(-1,3))
def palm(o,R,col,lobes,serr,vein=.6,sharp=1.55,floor=.20):
    a,b=26,241; th=np.linspace(-np.pi,np.pi,b); r=np.full(b,floor)
    for (x,l,wd) in lobes: r=np.maximum(r,l*np.exp(-np.abs((th-x)/wd)**sharp))
    r=r*(1+serr*np.sin(th*58)*np.sin(th*17)); u=np.linspace(0,1,a)[:,None]; rr=u*r[None]; q=np.zeros((a,b))
    for (x,l,wd) in lobes: d=np.abs(rr*np.sin(th-x)); q=np.maximum(q,np.exp(-(d/.013)**2)*(np.cos(th-x)>0)); s=rr*np.cos(th-x)-d*1.0; q=np.maximum(q,.6*np.exp(-(((s*9)%1-.5)/.08)**2)*(d<.16*l)*(np.cos(th-x)>.5))
    z=.03*np.sin(th*3)[None]*u-.012*q+.02*u*u; p=np.stack([o[0]+R*rr*np.sin(th),o[1]+R*rr*np.cos(th),z*R*np.ones_like(rr)],-1).reshape(-1,3); q=q[...,None]*vein; add(p,grid(a,b),(np.asarray(col)*(1-q)+(np.asarray(col)*1.6+.035)*q).reshape(-1,3))
def cell(i): return np.array([1.25+.5*(i%2), .75-.5*(i//2)])
gr=np.array([.050,.100,.022])
def stalk(a,b,r,c=(.12,.11,.045),z=-.01): tube([(*(np.array(a)*(1-t)+np.array(b)*t),z) for t in np.linspace(0,1,5)],[r*(1-.4*t) for t in np.linspace(0,1,5)],c)
c=cell(0); stalk(c+[0,-.24],c+[0,-.20],.006); blade(c+[0,-.215],0,.44,.148,gr*[1.1,1.1,.9],.05,8,.88,cup=.12,wav=.05)               # beech
c=cell(1); stalk(c+[0,-.24],c+[0,-.18],.006); blade(c+[0,-.20],0,.42,.205,gr*[1.15,1.05,1],.17,7,1.12,cup=.10,wav=.06)                # hazel
c=cell(2); stalk(c+[0,-.24],c+[0,-.02],.005,(.14,.07,.04))                                                                            # bramble
for a,L in ((-1.25,.215),(1.25,.215),(0,.25)): blade(c+[0,-.03],a,L,L*.36,gr*[.85,.92,.95]*g.uniform(.9,1.1),.20,6,.95,z0=.01*(a==0),cup=.14,wav=.06)
c=cell(3); stalk(c+[0,-.24],c+[0,0],.004,(.17,.10,.05))                                                                               # wood sorrel
palm(c,.235,np.array([.082,.150,.034]),[(x+d,1,.37) for x in (0,2.094,-2.094) for d in (-.27,.27)],0,.35,2.6,.07)
c=cell(4); stalk(c+[0,-.24],c+[0,-.08],.005); palm(c+[0,-.07],.29,gr*[.62,.72,.80],((0,1,.62),(1.02,.86,.58),(-1.02,.86,.58),(2.05,.66,.60),(-2.05,.66,.60)),.0,.75,1.25,.30)   # ivy
c=cell(5); stalk(c+[0,-.24],c+[0,-.10],.005,(.16,.07,.05)); palm(c+[0,-.09],.31,gr*[1.25,1.15,1],((0,1,.50),(.86,.95,.46),(-.86,.95,.46),(1.75,.66,.46),(-1.75,.66,.46)),.16,.55,1.15,.34)  # maple
def sprig(c,n,L,w,col,serr,nv,wood,zig):
    tube([(c[0]+zig*math.sin(t*9)*.02,c[1]-.24+.44*t,-.01) for t in np.linspace(0,1,14)],[.0055*(1-.75*t)+.0008 for t in np.linspace(0,1,14)],wood)
    for i in range(n):
        t=.10+.90*(i+.5)/n; sd=-1 if i%2 else 1; o=c+[zig*math.sin(t*9)*.02,-.24+.44*t]; k=L*g.uniform(.8,1.1)*(1-.35*t*t); blade(o,sd*(1.02-.55*t*t)+g.normal(0,.13),k,k*w,np.asarray(col)*g.uniform(.80,1.2),serr,nv,.95,z0=g.uniform(-.004,.012),cup=.16)
    blade(c+[zig*math.sin(9)*.02,.19],0,L*.62,L*.62*w,col,serr,nv,.95)
sprig(cell(6),17,.105,.30,np.array([.070,.125,.030]),.05,5,(.07,.09,.03),1); sprig(cell(7),9,.205,.33,np.array([.062,.115,.026]),.04,7,(.10,.065,.04),1)
V=np.concatenate(V); F=np.concatenate(F); C=np.concatenate(C); print('verts',len(V),'faces',len(F))
me=bpy.data.meshes.new('s'); me.from_pydata(V.tolist(),[],F.tolist()); me.polygons.foreach_set('use_smooth',np.ones(len(F),bool)); at=me.attributes.new('col','FLOAT_COLOR','POINT'); at.data.foreach_set('color',np.c_[C,np.ones(len(C))].astype(np.float32).ravel())
ob=bpy.data.objects.new('s',me); sc=bpy.context.scene; sc.collection.objects.link(ob); cam=bpy.data.cameras.new('c'); cam.type='ORTHO'; cam.ortho_scale=4.0; co=bpy.data.objects.new('c',cam); co.location=(0,0,2); sc.collection.objects.link(co); sc.camera=co
sc.render.engine='CYCLES'; sc.cycles.samples=16; sc.cycles.max_bounces=2; sc.cycles.use_denoising=False
try:
    pr=bpy.context.preferences.addons['cycles'].preferences; pr.compute_device_type='OPTIX'; pr.get_devices(); [setattr(x,'use',True) for x in pr.devices]; sc.cycles.device='GPU'
except Exception as e: print('cpu',e)
sc.render.film_transparent=True; sc.render.resolution_x=4096; sc.render.resolution_y=2048; sc.view_settings.view_transform='Raw'; sc.render.image_settings.file_format='PNG'; sc.render.image_settings.color_mode='RGBA'; sc.render.image_settings.color_depth='16'; sc.world=bpy.data.worlds.new('w')
def mat(kind):
    m=bpy.data.materials.new(kind); m.use_nodes=True; nt=m.node_tree; nt.nodes.clear(); o=nt.nodes.new('ShaderNodeOutputMaterial'); e=nt.nodes.new('ShaderNodeEmission'); nt.links.new(e.outputs[0],o.inputs[0])
    if kind=='color': a=nt.nodes.new('ShaderNodeAttribute'); a.attribute_name='col'; nt.links.new(a.outputs['Color'],e.inputs[0])
    if kind=='normal':
        q=nt.nodes.new('ShaderNodeNewGeometry'); v=nt.nodes.new('ShaderNodeVectorMath'); v.operation='MULTIPLY_ADD'; v.inputs[1].default_value=(.5,.5,.5); v.inputs[2].default_value=(.5,.5,.5); nt.links.new(q.outputs['Normal'],v.inputs[0]); nt.links.new(v.outputs[0],e.inputs[0])
    if kind=='ao': a=nt.nodes.new('ShaderNodeAmbientOcclusion'); a.inputs['Distance'].default_value=.05; nt.links.new(a.outputs['Color'],e.inputs[0])
    return m
for k in ('color','normal','ao'):
    me.materials.clear(); me.materials.append(mat(k)); sc.render.filepath=out+'/'+k+'.png'; bpy.ops.render.render(write_still=True); print('done',k)
