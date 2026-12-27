import sys,glob,os,numpy as np
from PIL import Image
from scipy import ndimage as nd
s=sys.argv[1]; T=f'C:/Users/schum/Lamario_Scans/{s}/textures/'; D=f'C:/Users/schum/Lamario_Work/Assets/Scans/{s}/{s}_Color.png'
c=np.array(Image.open(glob.glob(T+s+'_diff_2k.*')[0]).convert('RGB')); a=Image.open((glob.glob(T+s+'_alpha_2k.png')+glob.glob(T+s+'_opacity_2k.png'))[0]); a=np.array(a.convert('L') if a.mode!='I;16' else Image.fromarray((np.array(a)>>8).astype('uint8')))
k=nd.distance_transform_edt(a<225,return_distances=False,return_indices=True); c=c[k[0],k[1]]
Image.fromarray(np.dstack([c,a])).save(D); print(s,'open share',(a<100).mean().round(2))
