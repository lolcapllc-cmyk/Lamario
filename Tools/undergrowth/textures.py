# Packs the photographs: Leaves_Color (rgb + cut-out), Leaves_Relief (normal x, y, shade between leaflets).
import sys, numpy as np, skimage.io as io
from PIL import Image; from scipy import ndimage as N
d,out=sys.argv[1:]; L=lambda n:io.imread(d+'/'+n+'.png').astype(np.float32)/65535
c,n,o=L('color'),L('normal'),L('ao'); c,n,o=[x if x.max()<=1.01 and x[...,3].max()>.5 else x*257 for x in (c,n,o)]; a=c[...,3]; m=np.maximum(a,1e-3)[...,None]; print('cover',a.mean())
idx=N.distance_transform_edt(a<=.35,return_distances=False,return_indices=True); f=lambda x:(x[...,:3]/m)[idx[0],idx[1]]
rgb=np.clip(f(c),0,1); ao=np.clip(f(o)[...,0],0,1); nn=f(n)*2-1; nn*=np.sign(nn[...,2:3]+1e-9); nn/=np.linalg.norm(nn,axis=-1,keepdims=True)+1e-6
S=lambda x:np.where(x<.0031308,12.92*x,1.055*np.maximum(x,1e-6)**(1/2.4)-.055); q=lambda x:(np.clip(x,0,1)*255+.5).astype(np.uint8)
Image.fromarray(np.dstack([q(S(rgb)),q(a)])).save(out+'/Leaves_Color.png'); Image.fromarray(np.dstack([q(nn[...,0]*.5+.5),q(nn[...,1]*.5+.5),q(ao)])).save(out+'/Leaves_Relief.png')
