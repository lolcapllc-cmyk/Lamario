# Blender: four single spruce shoots, 28 cm long, needles all round: trees.py crosses two of each, so that near branches are round, not flat.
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
        dens=9 if level==0 else 7
        for _ in range(dens):
            if False: continue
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
for i in range(4):
    ox=(i-1.5)*.075; tone=rng.uniform(.88,1.12); base=np.array([ox,-.147,0.]); ax=np.array([rng.normal(0,.03),1,0.]); twig(base,ax,.272,.0024,0,0,tone)
    for k in range(int(rng.integers(2,5))):
        y=rng.uniform(.05,.20); a=rng.choice([-1,1])*math.radians(rng.uniform(26,40)); twig(base+np.array([ax[0]*y,y,0]),np.array([math.sin(a),math.cos(a),rng.normal(0,.5)]),rng.uniform(.03,.055),.0012,2,0,tone*1.1)
V=np.array(V);print('needles+twigs verts',len(V),'faces',len(F))
me=bpy.data.meshes.new('s'); me.from_pydata(V.tolist(),[],F)
at=me.attributes.new('col','FLOAT_COLOR','POINT'); at.data.foreach_set('color',np.c_[np.array(C),np.ones(len(C))].astype(np.float32).ravel())
ob=bpy.data.objects.new('s',me); sc=bpy.context.scene; sc.collection.objects.link(ob)
cam=bpy.data.cameras.new('c'); cam.type='ORTHO'; cam.ortho_scale=.30; co=bpy.data.objects.new('c',cam); co.location=(0,0,2); sc.collection.objects.link(co); sc.camera=co
sc.render.engine='CYCLES'; sc.cycles.samples=12; sc.cycles.max_bounces=2; sc.cycles.use_denoising=False
try:
    pr=bpy.context.preferences.addons['cycles'].preferences; pr.compute_device_type='OPTIX'; pr.get_devices(); [setattr(x,'use',True) for x in pr.devices]; sc.cycles.device='GPU'
except Exception as e: print('cpu',e)
sc.render.film_transparent=True; sc.render.resolution_x=2048; sc.render.resolution_y=2048; sc.render.filepath=out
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
