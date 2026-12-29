from grips import *
rr=.065; ps={1:(-20,-25,10,5,10),2:(9,0,0,0),3:(2,0,0,0),4:(-5,0,0,0),5:(-14,0,0,0),'wrist':(-28,0,0),'cup':6}
X=skin(dict(ps,wrist=(0,0,0))); c0=np.array([0,JH[A['finger3-1'],1]-.018,(JH[A['finger2-1'],2]+JH[A['finger5-1'],2])/2])
NT=np.nonzero(sum(W[:,A[f'finger1-{j}']] for j in(1,2,3))<.35)[0]; lo,hi=0,.12
for _ in range(40):
    m=(lo+hi)/2; e=np.linalg.norm(X[NT]-c0-[m,0,0],axis=1)-rr
    if np.sort(e)[:8].mean()<-.002: lo=m
    else: hi=m
c=c0+np.array([m,0,0]); E=lambda X:np.linalg.norm(X-c,axis=1)-rr; w=ps['wrist']; ps['wrist']=(0,0,0)
for f in range(1,6):
    seg=[np.nonzero(W[:,A[f'finger{f}-{j}']]>.7)[0] for j in(1,2,3)]; n0=0 if f>1 else 0
    def full(v): q=dict(ps); q[f]=((ps[f][0],*v) if f>1 else (v[0],v[1],0,v[2],10)); return q
    def fr(v):
        e=E(skin(full(v))); r=[(np.min(e[k])+t)*g for k,t,g in zip(seg[0 if f>1 else 1:],(.001,.0005,.0005),(500,800,900))]
        return np.array(r+list(np.minimum(0,e[np.concatenate(seg)]+.0015)*300)+list((np.array(v)-([30,25,15] if f>1 else [-15,-10,10]))/25*.4))
    s=min((least_squares(fr,x) for x in ([25,20,10],[10,10,5])),key=lambda s:s.cost); ps[f]=full(s.x)[f]; print(f,np.round(ps[f]),round(s.cost,2))
B=basis((0,1,0),(0,0,1)); ps['wrist']=w; Rw=mats(ps)['wrist'][0]; o=JH[A['wrist']]
# the hand level under the ball, the forearm coming up to it
R=B@Rw.T; C=Rw@(c-o)+o; np.savez('ball.npz',pose=flat(ps),R=R,t=-R@C); print('fore',R@bone('lowerarm02'))
ps={1:(5,10,0,5,5),2:(6,12,14,8),3:(1,10,14,8),4:(-3,10,15,9),5:(-9,12,16,10),'wrist':(-22,0,0),'cup':0}
B=basis((0,-1,0),(0,0,1)); Rw=mats(ps)['wrist'][0]; C=Rw@(np.array([-.012,.07,0])-o)+o; R=B@Rw.T; np.savez('flat.npz',pose=flat(ps),R=R,t=-R@C); print('fore',R@bone('lowerarm02'))
