import numpy as np, cv2, sys
from hand import *
d=np.load('out/grid.npz'); X,Nm,col,inside,mean=d['X'],d['N'],d['col'],d['inside'],d['mean']; S=X.shape[0]
rng=np.random.default_rng(3)
def noise3(P,f,seed):          # value noise in space, 0..1
    r=np.random.default_rng(seed).random((32,32,32)).astype(np.float32); q=P*f+100; i=np.floor(q).astype(int); t=(q-i).astype(np.float32); t=t*t*(3-2*t); o=0
    for a in (0,1):
        for b in (0,1):
            for c in (0,1):
                w=(t[...,0] if a else 1-t[...,0])*(t[...,1] if b else 1-t[...,1])*(t[...,2] if c else 1-t[...,2]); o=o+w*r[(i[...,0]+a)&31,(i[...,1]+b)&31,(i[...,2]+c)&31]
    return o
def soft(x): x=np.clip(x,0,1); return x*x*(3-2*x)
X=X.astype(np.float32); palm=soft((Nm[:,:,0]-.05)/.5); 
warp=np.stack([noise3(X,450,k) for k in (1,2,3)],-1)-.5
# the skin's own little furrows: lines crossing each other, in no direction of their own (metres of depth)
def furrows(f,seed): n=noise3(X+warp*.0012,f,seed); return np.abs(n-.5)*2
fine=np.minimum(furrows(900,4),furrows(850,5)); broad=np.minimum(furrows(420,6),furrows(380,7))
h=(np.clip(fine*2.2,0,1)*.000022+np.clip(broad*2.6,0,1)*.00003)*(1-.55*palm)+noise3(X,1500,8)*.00001
nail=np.zeros((S,S),np.float32); rim=nail.copy(); tipt=nail.copy(); red=nail.copy(); crease=nail.copy()
for f in range(1,6):
    for j in (2,3):
        J=JH[A[f'finger{f}-{j}']]; dd=unit(bone(f'finger{f}-{j}')+bone(f'finger{f}-{j-1}')); L=np.linalg.norm(JT[A[f'finger{f}-{j}']]-J); b_=back(f); b_=unit(b_-dd*(b_@dd)); side=np.cross(dd,b_)
        q=X-J; s=q@dd; o=q-s[...,None]*dd; r=np.linalg.norm(o,axis=2); near=soft((.0135-r)/.002); up=Nm@b_; lat=o@side
        wob=(noise3(X,240,20+f*3+j)-.5)*.0022+(noise3(X,900,40+f)-.5)*.0006
        # over the knuckle: folds across it
        amp=(.00016 if j==2 else .00010)*(.45 if f==1 and j==2 else 1); wid=.0085 if j==2 else .005; gap=.0019 if j==2 else .0015
        lines=.5+.5*np.cos((s+wob+lat**2*18)*2*np.pi/gap); k=near*soft((up-.15)/.5)*soft((wid-np.abs(s+.001))/(wid*.7))
        h-=amp*k*lines**2.2*(.45+.9*noise3(X,300,60+f)); red+=k*.6
        # under it: the creases where it bends
        for off,am in ((0,.00030),(-.0028,.00016)) if j==2 else ((0,.00024),):
            g=np.exp(-((s-off+wob*.6)/.0006)**2)*near*soft((-up-.05)/.5); h-=am*g; crease=np.maximum(crease,g*am/.0003)
    # the nail
    n=f'finger{f}-3'; J=JH[A[n]]; T=JT[A[n]]; dd=bone(n); L=np.linalg.norm(T-J); b_=back(f); b_=unit(b_-dd*(b_@dd)); side=np.cross(dd,b_)
    q=X-J; s=(q@dd)/L; o=q-(q@dd)[...,None]*dd; lat=o@side; up=o@b_; ok=(np.linalg.norm(o,axis=2)<.013)&(Nm@b_>.15)&(s>.2)&(s<1.5)
    if f==1 or f==3: print(f,L)
    np.save(f'out/n{f}.npy',np.stack([s,lat,np.where(ok,1,0)],-1))
np.savez('out/skinwork.npz',h=h,red=red,crease=crease,palm=palm)
# where the mesh itself has the nail: corners round the tip, seen from the back
