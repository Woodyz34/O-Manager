"""Writes the game's file: Assets/Resources/Hands/Hands3D.bytes, and out/view.bin for the check picture."""
import numpy as np, struct
import hand, fit
from hand import *
import tex
from bake import ARM
NAMES=['map','match','box','torch','lantern','ball','flat']
r=np.load('out/rest.npz'); Q=r['Q']; uv=tex.NUV; P0=r['P']
arm=(P0-JH[A['wrist']])@-bone('lowerarm02')
# a corner for every place on the picture
key=np.round(uv.reshape(-1,2)*4096).astype(np.int64); full=np.c_[Q.reshape(-1),key]; un,first,inv=np.unique(full,axis=0,return_index=True,return_inverse=True); inv=inv.reshape(-1)
vi=un[:,0]; cuv=uv.reshape(-1,2)[first]; T=inv.reshape(-1,4)
# the drawn-out arm needs few faces, but costs little; triangles wound so that the outside is the front in Unity
q=T if r['out']>0 else T[:,::-1]; tri=np.r_[q[:,[0,1,2]],q[:,[0,2,3]]]
tri=tri[(tri[:,0]!=tri[:,1])&(tri[:,1]!=tri[:,2])&(tri[:,0]!=tri[:,2])]
print('corners',len(vi),'triangles',len(tri)); assert len(vi)<65536
b=bytearray(b'HND1')+struct.pack('<iii',len(vi),len(tri)*3,len(NAMES))
b+=np.uint16(np.clip(cuv,0,1)*65535+.5).tobytes()+np.uint8(np.clip((arm[vi]+.05)/.5,0,1)*255+.5).tobytes()+tri.astype('<u2').tobytes()
# ---- The compass's strap round the thumb, and the thumb's shadow on the map ----
def strap():
    from scipy.spatial import ConvexHull, cKDTree
    d=np.load('map.npz'); ps=fit.unflat(d['pose']); M=mats(ps); R,t=d['R'],d['t']
    def at(n,p): R1,t1=M[n]; return R@(R1@p+t1)+t
    a,b2=at('finger1-2',JH[A['finger1-2']]),at('finger1-2',JT[A['finger1-2']]); ax=unit(b2-a); L=np.linalg.norm(b2-a); u=unit(np.cross(ax,[0,0,1.])); v=np.cross(ax,u)
    P=np.load('out/map.npz')['P']; W=.0215; mid=a+ax*(L*.40); near=np.linalg.norm(np.cross(P-mid,ax),axis=1)<.02
    K=96; rows=[-.5,-.5,-.47,-.36,-.18,0,.18,.36,.47,.5,.5]; lift=[-.0012,.0002,.0009,.0011,.0011,.0011,.0011,.0011,.0009,.0002,-.0012]; th=np.arange(K)*2*np.pi/K; rad=[]
    for r in rows:
        s=(P-mid)@ax-r*W; k=near&(np.abs(s)<.0022); q=np.c_[(P[k]-mid)@u,(P[k]-mid)@v]; H=q[ConvexHull(q).vertices]; n=len(H); o=np.zeros(K)
        for i,g in enumerate(th):
            e=np.array([np.cos(g),np.sin(g)]); best=0
            for j in range(n):
                p,w=H[j],H[(j+1)%n]-H[j]; det=e[0]*-w[1]+w[0]*e[1]
                if abs(det)<1e-15: continue
                T_=(p[0]*-w[1]+w[0]*p[1])/det; S_=(e[0]*p[1]-e[1]*p[0])/det
                if T_>0 and -1e-6<=S_<=1+1e-6: best=max(best,T_)
            o[i]=best
        rad.append(np.real(np.fft.ifft(np.fft.fft(o)*np.exp(-(np.fft.fftfreq(K,1/K)/14)**2))))
    rad=np.array(rad); w=np.exp(-(np.arange(-3,4)/1.6)**2); w/=w.sum(); rad=np.stack([np.convolve(np.pad(rad[:,i],3,'edge'),w,'valid') for i in range(K)],1)
    # where its end is folded back and sewn down, on the outer side
    c=np.degrees(th); side=np.degrees(np.arctan2(np.array([-1.,0.2,-.45])@v,np.array([-1.,0.2,-.45])@u))%360; off=(c-side+180)%360-180
    fold=.0013/(1+np.exp((np.abs(off)-24)/1.6))
    P_=[];U_=[]
    for i,(r,l) in enumerate(zip(rows,lift)):
        for j in range(K+1):
            q=j%K; rr=rad[i,q]+l+(fold[q] if l>0 else 0); P_.append(mid+ax*(r*W)+(u*np.cos(th[q])+v*np.sin(th[q]))*rr); U_.append((j*2*np.pi/K*.0125/.00052,(r*W+(l<0)*.0)/.00052))
    P_=np.array(P_); T_=[]
    for i in range(len(rows)-1):
        for j in range(K): e,f=i*(K+1)+j,(i+1)*(K+1)+j; T_+= [(e,e+1,f+1),(e,f+1,f)]
    T_=np.array(T_); N_=np.zeros_like(P_); q=np.cross(P_[T_[:,1]]-P_[T_[:,0]],P_[T_[:,2]]-P_[T_[:,0]])
    for k in range(3): np.add.at(N_,T_[:,k],q)
    for i in range(len(rows)): e=i*(K+1); N_[e]=N_[e+K]=N_[e]+N_[e+K]
    N_/=np.linalg.norm(N_,axis=1,keepdims=True)
    if np.sum(N_*(P_-mid))<0: N_*=-1; T_=T_[:,::-1]
    return P_.astype('<f4'),N_.astype('<f4'),np.array(U_,'<f4'),T_.astype('<u2')
def shadow():
    import cv2
    d=np.load('out/map.npz'); P,Q=d['P'],d['Q']; X0,X1,Y0,Y1=-.13,.05,-.13,.09; S=640; k=S/(X1-X0); H=int((Y1-Y0)*k); m=np.zeros((H,S),np.uint8)
    f=P[Q]; f=f[(f[:,:,2]<.001).all(1)]; h=np.maximum(0,-f[:,:,2]); x=f[:,:,0]+h*.35; y=f[:,:,1]-h*.55
    for a,b2 in zip(x,y): cv2.fillPoly(m,[np.int32(np.c_[(a-X0)*k,(Y1-b2)*k])],255)
    m=m.astype(np.float32)/255; m=.55*cv2.GaussianBlur(m,(0,0),k*.0016)+.45*cv2.GaussianBlur(m,(0,0),k*.0065)
    o=np.zeros((H,S,4),np.uint8); o[:,:,3]=np.uint8(m*.42*255); o=cv2.resize(o,(320,int(H/2)),interpolation=cv2.INTER_AREA); cv2.imwrite('out/HandShadow.png',o); print('shadow',o.shape,(X0,X1,Y0,Y1))
SP,SN,SU,ST=strap(); shadow(); print('strap',SP.min(0),SP.max(0))
V_={}
for n in NAMES:
    d=np.load(f'out/{n}.npz'); P,N,ao=d['P'][vi],d['N'][vi],d['ao'][vi]; lo=P.min(0); sz=float((P.max(0)-lo).max())
    b+=struct.pack('<4f',*lo,sz)+np.uint16((P-lo)/sz*65535+.5).astype('<u2').tobytes()+np.int8(np.round(N*127)).tobytes()+np.uint8(np.clip(ao,0,1)*255+.5).tobytes()
    V_[n]=(P,N,ao)
b+=struct.pack('<ii',len(SP),len(ST)*3)+SP.tobytes()+SN.tobytes()+SU.tobytes()+ST.tobytes()
open('/home/user/o-manager/Assets/Resources/Hands/Hands3D.bytes','wb').write(b); print(len(b))
np.savez('out/view.npz',SP=SP,SN=SN,SU=SU,ST=ST,uv=cuv,arm=arm[vi],tri=tri,**{n+k:v for n in NAMES for k,v in zip('PNA',V_[n])})
