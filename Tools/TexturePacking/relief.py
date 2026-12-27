import numpy as np
from PIL import Image
f='C:/Users/schum/Lamario_Work/Assets/Ground/Textures/Wall_CH.png'; i=np.array(Image.open(f)); np.save('wall_alpha_before.npy',i[...,3]) if not __import__('os').path.exists('wall_alpha_before.npy') else None
h=np.load('wall_alpha_before.npy').astype(np.float32)/255; s=1.1/64/.70
g=np.hypot(np.gradient(h,axis=0),np.gradient(h,axis=1))/s; print('steeper than allowed',(g>1).mean())
def env(h,sign):
    h=h*sign
    for step in (16,8,4,2,1)*2+(1,)*6:
        for dy,dx in ((0,1),(0,-1),(1,0),(-1,0),(1,1),(1,-1),(-1,1),(-1,-1)): h=np.minimum(h,np.roll(h,(dy*step,dx*step),(0,1))+s*step*(1.4142 if dy and dx else 1))
    return h*sign
o=(env(h,1)+env(h,-1))/2; i[...,3]=np.clip(o*255+.5,0,255); Image.fromarray(i).save(f); print('done',abs(o-h).mean())
