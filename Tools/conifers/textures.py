import sys, numpy as np, skimage.io as io
from PIL import Image; from scipy import ndimage as N
d,out=sys.argv[1:3]; NAME=sys.argv[3] if len(sys.argv)>3 else 'Spruce'
L=lambda n:io.imread(d+'/'+n+'.png').astype(np.float32)/255
c,n,o=L('color'),L('normal'),L('ao'); a=c[...,3]; m=np.maximum(a,1e-3)[...,None]; print('cover',a.mean())
ok=a>.35; idx=N.distance_transform_edt(~ok,return_distances=False,return_indices=True)
f=lambda x:(x[...,:3]/m)[idx[0],idx[1]]
rgb=np.clip(f(c),0,1); ao=np.clip(f(o)[...,0],0,1); nn=f(n)*2-1; nn/=np.linalg.norm(nn,axis=-1,keepdims=True)+1e-6
S=lambda x:np.where(x<.0031308,12.92*x,1.055*np.maximum(x,1e-6)**(1/2.4)-.055)
q=lambda x:(np.clip(x,0,1)*255+.5).astype(np.uint8)
Image.fromarray(np.dstack([q(S(rgb*(.45+.55*ao[...,None]))),q(a)])).save(out+'/'+NAME+'_Color.png')
nn[...,2]=np.abs(nn[...,2])*1.0+.25; nn/=np.linalg.norm(nn,axis=-1,keepdims=True); Image.fromarray(q(nn*.5+.5)).save(out+'/'+NAME+'_Normal.png')
t=S(rgb)*np.array([1.25,1.12,.6]); Image.fromarray(q(t)).save(out+'/'+NAME+'_Through.png')
g=np.zeros(a.shape+(4,),np.uint8); g[...,3]=q(.62+.0*a); g[...,1]=q(ao); Image.fromarray(g).save(out+'/'+NAME+'_Smooth.png'); Image.fromarray(np.dstack([q(ao)]*3)).save(out+'/'+NAME+'_AO.png')
