from scenes2 import *
def f2t(a,b):
    a,b=unit(a),unit(b); v=np.cross(a,b); c=a@b; K=np.array([[0,-v[2],v[1]],[v[2],0,-v[0]],[-v[1],v[0],0]]); return np.eye(3)+K+K@K/(1+c)
def slerpI(R,t):
    ang=math.acos(max(-1,min(1,(np.trace(R)-1)/2))); 
    if ang<1e-5: return R
    ax=np.array([R[2,1]-R[1,2],R[0,2]-R[2,0],R[1,0]-R[0,1]])/(2*math.sin(ang)); a=ang*t; K=np.array([[0,-ax[2],ax[1]],[ax[2],0,-ax[0]],[-ax[1],ax[0],0]]); return np.eye(3)+math.sin(a)*K+(1-math.cos(a))*K@K
def look(f):
    z=unit(f); x=unit(np.cross([0,1,0],z)); return np.array([x,np.cross(z,x),z]).T
def ex(yaw,x):
    a=math.radians(x); return look(yaw)@np.array([[1,0,0],[0,math.cos(a),-math.sin(a)],[0,math.sin(a),math.cos(a)]])
fl=lambda R:[float(x) for x in np.array(R).reshape(-1)]
sd=1.; right=True
stand=[-.22*sd,.95,.2]; way0=unit([-.42*sd,.8,.4]); way1=unit([-.4*sd,.36,.84])
up=unit([.05,.82,-.55]); al=np.array([.72,.2,.7]); al=unit(al-up*(al@up)); near=np.cross(al,up); near=near if near[2]<0 else -near   # box in the left hand
B=np.array([-.025*sd,-.085,.4])
def strike(w): return B+near*(.0225+.002)+al*(.002+.034*w)-way0*.07
def mh(at,d,**k):
    t,l=match(at,right=right,d=d,**k); t[0]['R']=fl(f2t(stand,d)); return t,l
L=dict(long=1); S=[]
for i,w in enumerate((0,1)):
    t,l=mh(strike(w),way0,**L); S.append(view(f'/tmp/y{i}.png',box(B,right=False,**L)+(t if w else t[:2]),at=(0,-.09,.4),fov=40))
wick=np.array([.05,-.12,.62]); t,l=mh(wick-way1*.074,way1,**L); S.append(view('/tmp/y2.png',t,at=(.05,-.12,.5),fov=45,lamp=dict(p=l,c=[1.7,1.,.48]),light=.1,**N))
arm=np.array([-.22,.71,.67]); kn=np.array([.08,-.2,.6]); R=slerpI(f2t(arm,kn-np.array([.2,-.3,-.05])),.7); S.append(view('/tmp/y3.png',[dict(k='hand',n='match',right=True,p=list(kn),R=fl(R),**L)],at=(.08,-.2,.6),fov=50))
ba=[0,.3,.95]
for i,hd in ((4,[.24,-.3,.5]),(5,[.14,-.6,.42]),(6,[.1,-.12,.8])):
    al_=np.array(hd)-np.array([.3,-.42,-.05]); R=look(al_)@look(ba).T; p=np.array(hd)+[0,.02,.05]
    S.append(view(f'/tmp/y{i}.png',[dict(k='hand',n='ball',right=True,p=list(p),R=fl(R),**L),lathe(p,[0,1,0],[[.065*math.sin(j*math.pi/14),-.065*math.cos(j*math.pi/14)] for j in range(15)],[.85,.88,.93])],at=(.1,-.2,.6) if i!=5 else (.1,-.5,.45),fov=65))
T=[]
for r in(0,1):
    s=1 if r else -1; sh=np.array([.2*s,-.25,-.12]); h=np.array([.26*s,-.4,.56]); d=h-sh; dn=max(0,math.degrees(math.atan2(-d[1],math.hypot(d[0],d[2])))-5); T.append(dict(k='hand',n='flat',right=bool(r),p=list(h),R=fl(ex([d[0],0,d[2]],dn*.6)),**L))
T.append(dict(k='solid',box=dict(c=[0,-.43,1.2],a=[1,0,0],b=[0,.01,0],d=[0,0,.75]),c=[.6,.7,.78])); S.append(view('/tmp/y7.png',T,at=(0,-.3,.6),fov=70))
json.dump(S,open('s4.json','w'))
