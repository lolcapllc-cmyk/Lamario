# Finds every leaf in the scanned leaf sheets and turns it upright: python cut.py out.npz  (run in the project folder)
import numpy as np, sys
from PIL import Image
from scipy import ndimage as nd
Image.MAX_IMAGE_PIXELS=None
F='Assets/Forest/Textures/'; M='Assets/Meadow/Textures/'; G='Assets/Grass/Textures/'
sheets={'horn':(F+'Carpinus_Betulus_LeafA_Cutout.png',F+'Carpinus_Betulus_LeafA_Normal.jpeg',F+'Carpinus_Betulus_LeafA_SubsurfaceColor.jpeg'),
 'beech':(F+'Carpinus_Betulus_Broadleaf_Leaf_Cutout.png',F+'Carpinus_Betulus_Broadleaf_Leaf_Normal.jpeg',F+'Carpinus_Betulus_Broadleaf_Leaf_SubsurfaceColor.jpeg'),
 'alder':(M+'MT_PM_V60_Alnus_cremastogyne_01_Leaf_01.png',G+'MT_PM_V60_Alnus_cremastogyne_01_Leaf_01_normal.jpg',G+'MT_PM_V60_Alnus_cremastogyne_01_Leaf_01_translucency.jpg'),
 'maple':(M+'MT_PM_V60_Acer_buergerianum_01_Leaf_01_C1.png',G+'MT_PM_V60_Acer_buergerianum_01_Leaf_01_normal.jpg',G+'MT_PM_V60_Acer_buergerianum_01_Leaf_01_translucency.jpg')}
out={}
for k,(c,n,t) in sheets.items():
    im=np.asarray(Image.open(c).convert('RGBA').resize((2048,2048),Image.LANCZOS)); a=im[...,3]>110
    lab,num=nd.label(nd.binary_opening(a,iterations=2)); boxes=[]
    for i,s in enumerate(nd.find_objects(lab)):
        m=lab[s]==i+1; h,w=m.shape; ar=m.sum()
        if ar<1500: continue
        fill=ar/(h*w); boxes.append((s[1].start,s[0].start,s[1].stop,s[0].stop,int(ar),round(fill,2)))
    print(k,num); [print('  ',i,b) for i,b in enumerate(boxes)]
    out[k]=np.array(boxes,float)
np.savez(sys.argv[1],**out)
