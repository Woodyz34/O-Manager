"""How the others hold a map (TvHandGrip): the sheet on the palm and all four fingers, the thumb on top -> under.npz; and the loose
fist of a hand that holds nothing -> fist.npz. The sheet lies in the frame of the game's hand bone (G): y from the wrist to the middle knuckle, x out of the palm."""
from grips import *
np.set_printoptions(precision=1,suppress=True)
_y=unit(JH[A['finger3-1']]); _z=np.array([0,0,1.]); _z=unit(_z-_y*(_z@_y)); G=np.array([np.cross(_y,_z),_y,_z]); _skin=skin; skin=lambda q:_skin(q)@G.T
X0=skin({1:(0,0,0,0,0),2:(0,0,0,0),3:(0,0,0,0),4:(0,0,0,0),5:(0,0,0,0)})
NF=np.nonzero(sum(W[:,A[f'finger{f}-{j}']] for f in range(1,6) for j in(1,2,3))<.6)[0]
K1=np.array([k for k in NF if V[k,1]>JH[A['finger3-1'],1]-.022 and abs(V[k,2])<.025]); S0=float(np.sort(X0[K1,0])[-6:].mean()); print('palm pads',S0)
S0+=.0024
def un(v): return {1:tuple(v[:5]),2:(5,*v[5:8]),3:(1,*v[8:11]),4:(-3,*v[11:14]),5:(-9,*v[14:17]),'wrist':(0,0,0),'cup':0}
want=np.array([-15,-15,10,10,10]+[-4,14,8]*4,float)
def ex(v):
    q=un(v); X=skin(q); M=mats(q); r=[]
    for f in (2,3,4,5):
        for j,g in ((2,500),(3,900)):
            k=np.nonzero(W[:,A[f'finger{f}-{j}']]>.7)[0]; top=np.max(X[k,0]); r.append((top-S0+(.001 if j==2 else .0002))*g)
        r+=list(np.maximum(0,X[FING[f],0]-S0-.0002)*400)
    p=X[PAD[1]]; r+=[(p[0]-S0-.0008)*900,(p[1]-.105)*150,(p[2]+.024)*150]
    k=TIP[1]; r+=list(np.minimum(0,X[k,0]-S0-.0006)*500)
    r+=list((G@M['finger1-3'][0]@back(1)-np.array([1.,0,0]))*2.2)
    return np.array(r+list((v-want)/np.array([22,22,22,18,18]+[12,12,8]*4)*.5))
s=least_squares(ex,want,bounds=([-60]*3+[-10,-15]+[-32,2,2]*4,[60]*3+[50,60]+[40,45,30]*4),max_nfev=60); q=un(s.x); X=skin(q)
print('under',round(s.cost,2),s.x,'thumb pad',X[PAD[1]]*1000,'S0',S0*1000)
print('tips',{f:(X[PAD[f]]*1000).round() for f in PAD}); np.savez('under.npz',pose=flat(q),R=G,t=np.zeros(3),s0=S0)
f={1:(18,34,12,18,28),2:(2,42,58,30),3:(0,50,64,34),4:(-1,56,66,36),5:(-4,60,64,34),'wrist':(0,0,0),'cup':6}
def fi(v):
    q=dict(f); q[1]=tuple(v); X=skin(q); M=mats(q); g=M['finger2-2'][0]; mid=X[MID2]; d=np.linalg.norm(X[TIP[1]][:,None]-X[FING[2]][None],axis=2).min()
    return np.array([(np.linalg.norm(X[PAD[1]]-mid)-.007)*200,(d-.0015)*500,*((v-np.array(f[1]))/20*.5)])
s=least_squares(fi,f[1],max_nfev=40); f[1]=tuple(s.x); print('fist thumb',s.x,round(s.cost,2)); np.savez('fist.npz',pose=flat(f),R=np.eye(3),t=np.zeros(3))
