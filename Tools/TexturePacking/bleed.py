import sys,numpy as np
from PIL import Image
from scipy import ndimage as nd
for f in sys.argv[1:]:
    i=np.array(Image.open(f)); 
    if i.ndim<3 or i.shape[2]<4 or i[...,3].min()>250: print('solid',f); continue
    k=nd.distance_transform_edt(i[...,3]<225,return_distances=False,return_indices=True); i[...,:3]=i[...,:3][k[0],k[1]]
    Image.fromarray(i).save(f); print('bled',f[-40:],i.shape)
