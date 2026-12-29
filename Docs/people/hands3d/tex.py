"""The skin's pictures: out/HandSkin.png (rgb: the skin's colour as a share of its middle, a: the palm) and
out/HandRelief.png (rg: slope, b: nail). From MakeHuman's CC0 skin, with creases and pores worked out of the hand's own shape."""
import numpy as np, cv2, hand
from hand import *
S=2048
d=np.load('out/rest.npz'); P,N,Q,uv=d['P'],d['N'],d['Q'],d['uv']
# where things lie on the picture: the hand's own two pieces big, the forearm small
HB=(.568,.006,.765,.172)
def lay(uv):
    u=uv.reshape(-1,2); hi=(uv[:,:,1].mean(1)<.3).repeat(4); o=np.zeros_like(u); k=.985/(HB[2]-HB[0])
    o[hi]=np.c_[(u[hi,0]-HB[0])*k+.007,(u[hi,1]-HB[1])*k+.006]
    a=u[~hi]; lo=a.min(0); sz=(a.max(0)-lo); k2=min(.6/sz[0],.125/sz[1]); o[~hi]=np.c_[(a[:,0]-lo[0])*k2*2.0+.01,(a[:,1]-lo[1])*k2+.868]
    return o.reshape(uv.shape)
NUV=lay(uv); print('uv',NUV.min((0,1)),NUV.max((0,1)))
if __name__=='__main__':
    K=16; g=(np.arange(K)+.5)/K; a,b=np.meshgrid(g,g); w=np.stack([(1-a)*(1-b),a*(1-b),a*b,(1-a)*b],-1).reshape(-1,4)
    T=np.tensordot(NUV,w,axes=(1,1)).transpose(0,2,1).reshape(-1,2); O=np.tensordot(uv,w,axes=(1,1)).transpose(0,2,1).reshape(-1,2)
    PP=np.tensordot(P[Q],w,axes=(1,1)).transpose(0,2,1).reshape(-1,3); NN=np.tensordot(N[Q],w,axes=(1,1)).transpose(0,2,1).reshape(-1,3)
    ix=np.clip((T[:,0]*S).astype(int),0,S-1); iy=np.clip(((1-T[:,1])*S).astype(int),0,S-1); k=iy*S+ix; cnt=np.bincount(k,minlength=S*S).astype(np.float32)
    def grid(v): return np.stack([np.bincount(k,v[:,c],minlength=S*S) for c in range(v.shape[1])],-1).reshape(S,S,-1).astype(np.float32)
    G=grid(np.c_[PP,NN,O]); C=cnt.reshape(S,S).copy(); inside=C>0
    for r in (3,3,5,9,17,33):          # what no corner fell on, and a rim outside, from what is beside it
        c2=cv2.boxFilter(C,-1,(r,r),normalize=False); g2=np.stack([cv2.boxFilter(G[:,:,q],-1,(r,r),normalize=False) for q in range(8)],-1); m=C<=0; G[m]=g2[m]; C[m]=c2[m]
    G/=np.maximum(C,1e-9)[:,:,None]; X,Nm,O=G[:,:,:3],G[:,:,3:6],G[:,:,6:]
    Nm/=np.maximum(np.linalg.norm(Nm,axis=2,keepdims=True),1e-9)
    src=cv2.imread('/tmp/mh/package/assets/textures/skin_young_caucasian_male.jpg').astype(np.float32)
    col=cv2.remap(src,O[:,:,0]*src.shape[1]-.5,(1-O[:,:,1])*src.shape[0]-.5,cv2.INTER_CUBIC,borderMode=cv2.BORDER_REPLICATE)[:,:,::-1]
    mean=np.median(col[inside&(X[:,:,1]>.01)],0); print('mean',mean)
    np.savez_compressed('out/grid.npz',X=X,N=Nm,col=col,inside=inside,mean=mean)
