# (2026-12-29) the map grip again: the sheet's left edge runs in between thumb and first finger, and all four fingers go round it and lie behind; nothing but the thumb
# is in front of the sheet beside it. The strap stays where Anders put it.
from fit import *
EDGE=-.079
d0=np.load('map_before.npz'); p0=d0['pose']; R0=d0['R']; t0=d0['t']
FG=np.nonzero(sum(W[:,A[f'finger1-{j}']] for j in(1,2,3))<.25)[0]; FG=FG[V[FG,1]>.012]
wf=sum(W[:,A[f'finger{f}-{j}']] for f in(2,3,4,5) for j in(1,2,3))[FG]; FG=FG[wf>.35][::3]
def strap(ps,R,t):
    M=mats(ps); h=M['finger1-2'][0]@JH[A['finger1-2']]+M['finger1-2'][1]; h3=M['finger1-3'][0]@JH[A['finger1-3']]+M['finger1-3'][1]; return h,h3
def P(ps,R,t,q=.4):
    h,h3=strap(ps,R,t); return (h+(h3-h)*q)@R.T+t
S0=np.array([float(x) for x in open('strap0.txt').read().split()])
TD=unit(np.array([np.sin(np.radians(24)),np.cos(np.radians(24)),.10]))
lo=flat({1:(-45,-45,-45,-15,-25),2:(-12,20,0,0),3:(-8,20,0,0),4:(-8,20,0,0),5:(-15,20,0,0),'wrist':(-25,-25,-10),'cup':0}); hi=flat({1:(45,45,45,40,40),2:(12,92,75,45),3:(8,92,75,45),4:(8,92,75,45),5:(15,92,75,45),'wrist':(35,28,10),'cup':10})+1e-3
p0=np.clip(p0,lo+1e-3,hi-1e-3)
rest=flat({1:(0,0,0,0,0),2:(3,70,40,18),3:(0,74,42,20),4:(0,76,44,20),5:(-3,76,44,20),'wrist':(0,8,0),'cup':3})
def res(v,full=False):
    a=v[:3]; t=v[3:6]*.01; ps=unflat(v[6:]); M=mats(ps); X=skin(ps); R=rot([1,0,0],a[0])@rot([0,1,0],a[1])@rot([0,0,1],a[2])@R0; Y=X@R.T+t
    r=list((P(ps,R,t)-S0)*np.array([700,700,250]))
    r+=[(Y[PAD[1],2]+.0006)*700]; r+=list(np.maximum(0,Y[TIP[1],2]+.0002)*500)
    r+=list((R@bdir(M,'finger1-3')-TD)*4)+list((R@bdir(M,'finger1-2')-unit(TD+[0,0,.08]))*3)+list((R@nail(M,1)-unit([-.18,.05,-.98]))*3)
    # what lies inside the edge is behind the sheet
    q=Y[FG]; ins=1/(1+np.exp(-(q[:,0]-EDGE-.001)/.0012)); r+=list(np.minimum(0,q[:,2]-.0012)*ins*220)
    for f in (2,3,4,5):
        r.append((Y[PAD[f],2]-.0020)*350)
        r+=list((R@bdir(M,f'finger{f}-3')-unit(np.array([1,-.10*(f-2),.0])))*.8)
    r+=list((v[6:]-rest)/np.array([20]*5+[6,30,30,18]*4+[14,16,8,10])*.3)
    r+=list((R@bone('lowerarm02')-unit(np.array([.10,.95,.25])))*2.5); r+=list(a*.6)
    return (Y,R,t,ps) if full else np.array(r)
best=None
for a1 in (0,.3,-.3):
    v0=np.concatenate([[0,a1,0],t0*100,p0]); s=least_squares(res,v0,bounds=(np.concatenate([[-.9]*3,[-30]*3,lo]),np.concatenate([[.9]*3,[30]*3,hi])),max_nfev=45); print(a1,round(s.cost,2),flush=True)
    if best is None or s.cost<best.cost: best=s
Y,R,t,ps=res(best.x,True); print({k:np.round(x,1) for k,x in ps.items()},best.x[:6].round(3),'strap err',(P(ps,R,t)-S0).round(4),'fore',(R@bone('lowerarm02')).round(2))
np.savez('map.npz',pose=flat(ps),R=R,t=t)
