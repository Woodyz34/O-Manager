from grips import *
import sys
SH=float(sys.argv[6]) if len(sys.argv)>6 else .024    # how far behind the torch's middle the hand is
r0=.0198; TH=np.radians(float(sys.argv[1]) if len(sys.argv)>1 else 62); d=np.array([0,np.sin(TH),-np.cos(TH)])
Y3=JH[A['finger3-1'],1]; Z2=JH[A['finger2-1'],2]; Z5=JH[A['finger5-1'],2]; zm=(Z2+Z5)/2
OUT=np.array([0,np.cos(TH),np.sin(TH)])   # the torch's far side, where the fingers go down round it
NT=np.nonzero(sum(W[:,A[f'finger1-{j}']] for j in(1,2,3))<.35)[0]; NT=NT[(V[NT,1]>0)]
ps={1:(-20,-20,0,0,5),2:(3,0,0,0),3:(0,0,0,0),4:(-1,0,0,0),5:(-5,0,0,0),'wrist':(0,0,0),'cup':8}
def e_of(X,at): q=X-at; s=q@d; return np.linalg.norm(q-np.outer(s,d),axis=1)-r0, (s>-.1)&(s<.037)
X=skin(ps); lo,hi=-.03,.06
MCPB=np.array([k for k in NT if V[k,1]<Y3+.004])
for _ in range(40):
    m=(lo+hi)/2; at=np.array([m,Y3-float(sys.argv[5] if len(sys.argv)>5 else .030),zm]); e,i=e_of(X,at)
    q=np.sort(e[MCPB])[:6].mean()
    if q<-.0022: lo=m
    else: hi=m
at=at+d*0
print('at',at)
for f in (2,3,4,5):
    seg=[np.nonzero(W[:,A[f'finger{f}-{j}']]>.75)[0] for j in(1,2,3)]
    def fr(v):
        q=dict(ps); q[f]=(ps[f][0],*v); X=skin(q); e,i=e_of(X,at); r=[]
        for j in range(3):
            k=seg[j]
            if j==0: k=k[np.argsort(V[k,1])[len(k)//2:]]
            r.append((np.min(e[k])+[.0012,.0006,.0004][j])*[60,120,200][j]); r+=list(np.minimum(0,e[k]+.0012)*400)
        c=X[PAD[f]]-at; c=c-d*(c@d); r+=[(np.linalg.norm(c)-r0-.0006)*500,np.minimum(0,c@OUT-.004)*500]
        r+=[(v[2]-.62*v[1])/12]
        return np.array(r+list((v-np.array([48,42,30]))/25*.5))
    bs=min((least_squares(fr,x0,bounds=([-5,0,0],[95,70 if f==2 else 105,60])) for x0 in ([30,30,25],[20,10,10],[35,45,45],[60,60,30],[45,20,20],[15,45,35],[50,45,30],[10,20,40])),key=lambda s:s.cost)
    ps[f]=(ps[f][0],*bs.x); print(f,np.round(bs.x),round(bs.cost,2))
# (the first finger lies along the torch's side, just clear of the thicker neck)
def clear(v):
    q=dict(ps); q[2]=(-3,*v); X=skin(q); k=np.nonzero(sum(W[:,A[f'finger2-{j}']] for j in(2,3))>.5)[0]; c=X[k]-at; z=c@d; r=np.linalg.norm(c-np.outer(z,d),axis=1); rr=np.where(z>SH+.035,.0250,r0)
    return (r-rr).min(),r,rr
bi=None
for a1 in range(-24,21,2):
    for a2 in range(4,41,3):
        g,r,rr=clear((a1,a2,a2*.62))
        if g<-.0014: continue
        p=skin({**ps,2:(-3,a1,a2,a2*.62)})[PAD[2]]-at; zz=p@d; h=abs(np.linalg.norm(p-zz*d)-(.0250 if zz>SH+.035 else r0)); c=h*300+g*200+max(0,OUT@p*-1)*0+abs(a1)/60+abs(a2-18)/40
        if bi is None or c<bi[0]: bi=(c,a1,a2,g,h)
print('first',bi); ps[2]=(-3,bi[1],bi[2],bi[2]*.62)
def res(v):
    q=dict(ps); q[1]=tuple(v); M=mats(q); X=skin(q); e,i=e_of(X,at); k=FING[1]; g=back(1)
    c=X[PAD[1]]-at; n=c-d*(c@d); n=unit(n)
    return np.array([(np.min(e[TIP[1]])+.0004)*700,*(np.minimum(0,e[k]+.0012)*300),*((M['finger1-3'][0]@g-n)*2.0),*((bdir(M,'finger1-3')-d)*1.2),*((v-np.array([-15,-5,5,5,10]))/20*.4)])
s=least_squares(res,[-20,-10,0,5,10],bounds=([-60,-60,-60,-15,-20],[60,60,60,50,60])); ps[1]=tuple(s.x); print('thumb',np.round(s.x),round(s.cost,2))
# into the torch's own frame: d is +z; the palm is against its outer side and the thumb on top of it (Anders 2026-12-29)
a=np.array([1.,0,0]); a=unit(a-d*(a@d)); B=np.array([a,np.cross(d,a),d]).T
bw=None
A0=float(sys.argv[3]) if len(sys.argv)>3 else 0; FY=float(sys.argv[4]) if len(sys.argv)>4 else .25
for ang in np.arange(A0-8,A0+9,4):
    P=np.array([np.cos(np.radians(ang)),np.sin(np.radians(ang)),0]); T=np.array([P,np.cross([0,0,1.],P),[0,0,1.]]).T; R=T@B.T
    fore=unit(np.array([.16,FY,.95]))
    for fl in range(-30,41,5):
        for dv in range(-22,35,4):
            q=dict(ps); q['wrist']=(fl,dv,0); Rw=mats(q)['wrist'][0]; c=np.linalg.norm(R@Rw.T@bone('lowerarm02')-fore)*5+abs(fl)/120+abs(dv)/90+abs(ang-A0)/60
            if bw is None or c<bw[0]: bw=(c,fl,dv,ang,R)
R=bw[4]
print('wrist',bw[:4])
ps['wrist']=(bw[1],bw[2],0); Rw=mats(ps)['wrist'][0]; o=JH[A['wrist']]
# with the wrist bent the hand itself turns: undo it
R2=R@Rw.T; t2=-R@at; t2=R@o-R2@o+t2
np.savez(sys.argv[2] if len(sys.argv)>2 else 'torch.npz',pose=flat(ps),R=R2,t=t2+np.array([0,0,-SH])); print('fore',(R2@bone('lowerarm02')).round(2))

X=skin(ps)@R2.T+t2+np.array([0,0,-SH])
for f in range(1,6): p=X[PAD[f]]; print(f,'pad',p.round(3),'deg',round(np.degrees(np.arctan2(p[1],p[0]))))
