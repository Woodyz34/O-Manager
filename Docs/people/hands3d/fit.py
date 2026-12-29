import numpy as np, json, sys
from scipy.optimize import least_squares
from scipy.interpolate import LinearNDInterpolator
from hand import *
def flat(p): return np.concatenate([np.array(p[f],float) for f in range(1,6)]+[np.array(p.get('wrist',(0,0,0)),float),[p.get('cup',0)]])
def unflat(v):
    p={1:tuple(v[:5])}; 
    for f in range(2,6): p[f]=tuple(v[5+4*(f-2):9+4*(f-2)])
    p['wrist']=tuple(v[21:24]); p['cup']=v[24]; return p
FING={f:np.nonzero(sum(W[:,A[f'finger{f}-{j}']] for j in (1,2,3))>.5)[0] for f in range(1,6)}
TIP={f:np.nonzero(W[:,A[f'finger{f}-3']]>.5)[0] for f in range(1,6)}
PALM=np.nonzero((N0[:,0]>.25)&(V[:,1]>.005)&(V[:,1]<JH[A['finger3-1'],1]+.004)&(sum(W[:,A[f'finger{f}-{j}']] for f in range(1,6) for j in(1,2,3))<.5))[0]
def nail(M,f): return M[f'finger{f}-3'][0]@back(f)
def bdir(M,n): return M[n][0]@bone(n)
def curled(X,fs):
    """how far the fingers' ends are from lying on the palm: the palm under them, a little gap"""
    g=LinearNDInterpolator(X[PALM][:,1:],X[PALM][:,0],fill_value=-.02); r=[]
    for f in fs:
        k=TIP[f]; d=X[k,0]-g(X[k][:,1:]); r+= [(np.min(d)-.0005)*900, *(np.minimum(0,d-.0005)*300)]
    return r
