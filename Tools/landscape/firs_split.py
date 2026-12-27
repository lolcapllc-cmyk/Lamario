import numpy as np, sys
sys.path.insert(0,'.')
from fbx import load
from scipy.sparse import coo_matrix
from scipy.sparse.csgraph import connected_components
from collections import Counter
top=[t for t in load('C:/Users/schum/Lamario_Scans/fir_sapling_medium/fir_sapling_medium.fbx') if t[0]=='Objects'][0]
for gi,g in enumerate([g for g in top[2] if g[0]=='Geometry']):
    d={k[0]:k for k in g[2]}
    v=d['Vertices'][1][0].reshape(-1,3); pi=d['PolygonVertexIndex'][1][0]; mat=[q for q in d['LayerElementMaterial'][2] if q[0]=='Materials'][0][1][0]
    end=pi<0; idx=np.where(end,~pi,pi); poly=np.concatenate([[0],np.cumsum(end)[:-1]])
    last=np.concatenate([[True],end[:-1]]); e0=idx[:-1][~end[:-1]]; e1=idx[1:][~end[:-1]]
    n,lab=connected_components(coo_matrix((np.ones(len(e0)),(e0,e1)),shape=(len(v),len(v))),directed=False)
    vm=np.zeros(len(v),int); vm[idx]=mat[poly]
    print(g[1][1][:14],'bounds',v.min(0),v.max(0),'pieces',n)
    size=np.bincount(lab); first=np.unique(lab,return_index=True)[1]; m=vm[first]
    for k in range(3):
        c=Counter(size[m==k]); print(' mat',k,'pieces',(m==k).sum(),c.most_common(12))
    np.savez(f'fir{gi}.npz',v=v,lab=lab,mat=vm,idx=idx,poly=poly,pmat=mat)
    if gi==0:
        for s,_ in Counter(size[m==1]).most_common(4):
            i=np.flatnonzero((size==s)&(m==1))[0]; p=v[lab==i]; q=p-p.mean(0); print('  piece',s,'spread',np.linalg.svd(q,full_matrices=False)[1]/np.sqrt(len(q)))
