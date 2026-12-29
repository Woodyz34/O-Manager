import numpy as np
b=np.load('/home/user/h3/base.npz'); arm=list(b['arm']); JH=b['JH'].copy(); JT=b['JT'].copy(); UV=b['UV']; F=b['F']; FU=b['FU']
A={n[:-2]:k for k,n in enumerate(arm)}
w0=JH[A['wrist']]; y=JT[A['finger3-3']]-w0; y/=np.linalg.norm(y)
z=JH[A['finger5-1']]-JH[A['finger2-1']]; z-=y*(z@y); z/=np.linalg.norm(z); p=-np.cross(y,z)
R0=np.array([p,y,z])                    # hand frame: x out of the palm, y along the fingers, z towards the little finger
V=(b['V']-w0)@R0.T; JH=(JH-w0)@R0.T; JT=(JT-w0)@R0.T
# (the runner's hand: 19 cm from the wrist to the tip)
S=0.19/JT[A['finger3-3'],1]; V*=S; JH*=S; JT*=S
W=b['W']/b['W'].sum(1,keepdims=True)
# (2026-12-29, Anders: the thumb was far too long beside his own) its two outer bones shorter, and a little thicker
THUMB=(.76,.90); THICK=1.07
def short(P,WT):
    P=P.copy(); h2,h3,t3=TH0; d2=(h3-h2)/np.linalg.norm(h3-h2); d3=(t3-h3)/np.linalg.norm(t3-h3); w2,w3=WT[:,A['finger1-2']][:,None],WT[:,A['finger1-3']][:,None]
    a2=(P-h2)@d2; a3=(P-h3)@d3; r2=P-h2-np.outer(a2,d2); r3=P-h3-np.outer(a3,d3)
    m2=(THUMB[0]-1)*np.outer(np.maximum(a2,0),d2)+(THICK-1)*r2; m3=(THUMB[0]-1)*(h3-h2)+(THUMB[1]-1)*np.outer(a3,d3)+(THICK-1)*r3
    return P+w2*m2+w3*m3
TH0=(JH[A['finger1-2']].copy(),JH[A['finger1-3']].copy(),JT[A['finger1-3']].copy()); V=short(V,W)
_h2,_h3,_t3=TH0; JH[A['finger1-3']]=_h2+(_h3-_h2)*THUMB[0]; JT[A['finger1-2']]=JH[A['finger1-3']]; JT[A['finger1-3']]=JH[A['finger1-3']]+(_t3-_h3)*THUMB[1]
order=['lowerarm01','lowerarm02','wrist','metacarpal1','metacarpal2','metacarpal3','metacarpal4']+[f'finger{f}-{j}' for f in range(1,6) for j in(1,2,3)]
parent={'lowerarm02':None,'lowerarm01':'lowerarm02','wrist':'lowerarm02'}
for k in range(1,5): parent[f'metacarpal{k}']='wrist'; parent[f'finger{k+1}-1']=f'metacarpal{k}'
parent['finger1-1']='wrist'
for f in range(1,6): parent[f'finger{f}-2']=f'finger{f}-1'; parent[f'finger{f}-3']=f'finger{f}-2'
def unit(v): return v/np.linalg.norm(v)
def bone(n): return unit(JT[A[n]]-JH[A[n]])
def vnormals(V):
    N=np.zeros_like(V)
    q=np.cross(V[F[:,2]]-V[F[:,0]],V[F[:,3]]-V[F[:,1]])
    for k in range(4): np.add.at(N,F[:,k],q)
    return N/np.maximum(np.linalg.norm(N,axis=1,keepdims=True),1e-12)
N0=vnormals(V)
NAIL1=unit(np.array([-0.15,-0.05,-1.0])); 
def back(f): 
    n=NAIL1 if f==1 else np.array([-1.,0,0]); d=bone(f'finger{f}-3'); return unit(n-d*(n@d))
AX={}
for f in range(1,6):
    for j in (1,2,3):
        d=bone(f'finger{f}-{j}'); n=back(f); n=unit(n-d*(n@d)); AX[f,j]=unit(np.cross(d,-n))
def rot(a,t):
    a=unit(np.asarray(a,float)); K=np.array([[0,-a[2],a[1]],[a[2],0,-a[0]],[-a[1],a[0],0]]); return np.eye(3)+np.sin(t)*K+(1-np.cos(t))*K@K
def pads():
    out={}
    for f in range(1,6):
        n=f'finger{f}-3'; h,t=JH[A[n]],JT[A[n]]; d=bone(n); s=(V-h)@d/np.linalg.norm(t-h); off=V-h-np.outer((V-h)@d,d)
        ok=(W[:,A[n]]>.6)&(s>.35)&(s<.75); k=np.nonzero(ok)[0]
        out[f]=k[np.argmax(off[k]@-back(f)-np.abs(s[k]-.55)*.004)]
    return out
PAD=pads()
D=np.pi/180
# pose: {f:(spread, mcp, pip, dip)} degrees; thumb 1:(cmc rotation vector in the hand frame (3), mcp, ip); 'wrist':(flex, deviate, twist)
def mats(pose):
    M={}
    def add(n,R,at):
        q=parent[n]; Rp,tp=M[q] if q else (np.eye(3),np.zeros(3))
        # rotate about `at` (rest place) by R, in the parent's space
        M[n]=(Rp@R, Rp@(at-R@at)+tp)
    M['lowerarm02']=(np.eye(3),np.zeros(3)); M['lowerarm01']=M['lowerarm02']
    fl,dv,tw=pose.get('wrist',(0,0,0)); add('wrist',rot([1,0,0],dv*D)@rot([0,0,-1],fl*D)@rot([0,1,0],tw*D)@pose.get('turn',np.eye(3)),JH[A['wrist']])
    for k in range(1,5):
        c=pose.get('cup',0)*[0,0,.35,1][k-1]; n=f'metacarpal{k}'; add(n,rot(np.cross(bone(n),[1,0,0]),c*D),JH[A[n]])
    for f in range(1,6):
        if f==1:
            a=np.array(pose[1][:3],float)*D; t=np.linalg.norm(a); add('finger1-1',rot(a,t) if t>1e-9 else np.eye(3),JH[A['finger1-1']]); fl=pose[1][3:]
        else:
            add(f'finger{f}-1',rot([1,0,0],pose[f][0]*D)@rot(AX[f,1],pose[f][1]*D),JH[A[f'finger{f}-1']]); fl=pose[f][2:]
        for j,a in zip((2,3),fl): add(f'finger{f}-{j}',rot(AX[f,j],a*D),JH[A[f'finger{f}-{j}']])
    return M
def quat(R):
    t=np.trace(R)
    if t>0: s=np.sqrt(t+1)*2; q=[s/4,(R[2,1]-R[1,2])/s,(R[0,2]-R[2,0])/s,(R[1,0]-R[0,1])/s]
    else:
        i=int(np.argmax(np.diag(R))); j,k=(i+1)%3,(i+2)%3; s=np.sqrt(max(1e-12,1+R[i,i]-R[j,j]-R[k,k]))*2; q=[0]*4; q[0]=(R[k,j]-R[j,k])/s; q[i+1]=s/4; q[j+1]=(R[j,i]+R[i,j])/s; q[k+1]=(R[k,i]+R[i,k])/s
    return np.array(q)
def qmul(a,b):
    w1,x1,y1,z1=a; w2,x2,y2,z2=b
    return np.array([w1*w2-x1*x2-y1*y2-z1*z2,w1*x2+x1*w2+y1*z2-z1*y2,w1*y2-x1*z2+y1*w2+z1*x2,w1*z2+x1*y2-y1*x2+z1*w2])
def skin(pose,P=None,WT=None,keep=.55):
    """The hand in a pose, blended half by dual quaternions (round joints), half linearly (soft folds)."""
    P=V if P is None else P; WT=W if WT is None else WT
    M=mats(pose); names=[n[:-2] for n in arm]
    Q=np.zeros((len(names),8)); lin=np.zeros((len(P),3)); ref=None
    for k,n in enumerate(names):
        R,t=M[n]; q=quat(R); 
        if n=='wrist': ref=q
    for k,n in enumerate(names):
        R,t=M[n]; q=quat(R); q=q if q@ref>=0 else -q
        Q[k,:4]=q; Q[k,4:]=.5*qmul(np.array([0,*t]),q); lin+=WT[:,k:k+1]*(P@R.T+t)
    B=WT@Q; l=np.linalg.norm(B[:,:4],axis=1,keepdims=True); B/=l
    r,d=B[:,:4],B[:,4:]; u=r[:,1:]; w=r[:,:1]
    X=P+2*np.cross(u,np.cross(u,P)+w*P)+2*(w*d[:,1:]-d[:,:1]*u+np.cross(u,d[:,1:]))
    return X*keep+lin*(1-keep)
REST={1:(0,0,0,0,0),2:(0,0,0,0),3:(0,0,0,0),4:(0,0,0,0),5:(0,0,0,0)}
