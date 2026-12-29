from scenes import *
def lathe(o,ax,pts,c,**k): return dict(k='solid',o=list(map(float,o)),ax=list(map(float,ax)),lathe=pts,c=c,**k)
def flame(o,h): return lathe(o,[0,1,0],[[0.0,.1*h],[h*.115*.76,.16*h],[h*.115,.28*h],[h*.105,.45*h],[h*.06,.64*h],[0,.78*h]],[1,.85,.5],glow=1)
def match(p,right=False,d=None,h='match',**k):
    s=-1 if right else 1; d=unit(d if d is not None else [.22*s,.95,.2]); tip=np.array(p)+d*.07
    t=[dict(k='hand',n=h,right=right,p=list(p),**k),lathe(np.array(p),d,[[0,-.014],[.0021,-.014],[.0021,.05],[.0012,.07],[0,.0705]],[.45,.28,.12])]
    if d is not None: t.append(flame(tip-np.array([0,.0045,0]),.034))
    return t,list(tip+[0,.012,0])
def lantern(p,right=False,**k):
    p=np.array(p); iron=[.045,.043,.04]; t=[dict(k='hand',n='lantern',right=right,p=list(p),**k)]
    b=lambda c,a:dict(k='solid',box=dict(c=[float(x) for x in p+np.array(c)],a=[a[0],0,0],b=[0,a[1],0],d=[0,0,a[2]]),c=iron)
    t.append(lathe(p+[0,-.002,0],[1,0,0],[[0,-.021],[.0074,-.015],[.0074,.015],[0,.021]],[.25,.14,.04]))
    last=np.array([-.047,-.098,0])
    for i in range(1,15):
        a=math.pi*i/14; q=np.array([-.047*math.cos(a),-.098+.098*math.sin(a)**.7,0]); l=np.linalg.norm(q-last); t.append(lathe(p+last,unit(q-last),[[.0021,0],[.0021,l]],iron)); last=q
    t.append(lathe(p,[0,1,0],[[.018,-.098],[.018,-.075],[.026,-.079],[.026,-.075],[0,-.068]],iron))
    t+=[b([0,-.112,0],[.05,.012,.05]),b([0,-.13,0],[.062,.006,.062]),b([0,-.298,0],[.062,.012,.062])]+[b([x,-.21,z],[.004,.08,.004]) for x in(-.056,.056) for z in(-.056,.056)]
    t+=[lathe(p,[0,1,0],[[0,-.29],[.014,-.29],[.014,-.243],[0,-.242]],[.75,.68,.5]),flame(p+[0,-.238,0],.032)]
    return t,list(p+[0,-.225,0])
def torch(p,right=False,**k):
    w=unit(np.array([0,0,14.])-p); K=[.02,.02,.022]
    return [dict(k='hand',n='torch',right=right,p=list(p),**k),lathe(p,w,[[0,-.096],[.0175,-.0935],[.0185,-.066],[.0195,-.062],[.0195,.034],[.021,.036],[.021,.074],[.0315,.084],[.0335,.087],[.0335,.108],[.0345,.1115],[.0345,.1265],[.028,.1255]],K)]
def box(p,right=False,**k):
    s=-1 if right else 1; up=unit([.05*s,.82,-.55]); al=np.array([.72*s,.2,.7]); al=unit(al-up*(al@up)); near=np.cross(up,al)
    return [dict(k='hand',n='box',right=right,p=list(p),**k),dict(k='solid',box=dict(c=list(p),a=list(al*.037),b=list(up*.008),d=list(near*.0225)),c=[.05,.15,.3])]
def view(out,things,at=(0,0,1),fov=62,w=1000,h=640,**k): return dict(out=out,w=w,h=h,fov=fov,**{'from':[0,0,0]},at=list(at),things=things,**k)
N=dict(bg=[.004,.006,.012])
if __name__=='__main__':
    S=[]; t,l=match([-.11,-.105,.36],long=0); S.append(view('/tmp/x0.png',t,at=(-.08,-.08,.36),fov=26,lamp=dict(p=l,c=[1.7,1.0,.48]),light=.1,**N))
    t,l=match([-.11,-.105,.36],long=1); S.append(view('/tmp/x1.png',t,at=(-.12,-.12,.36),fov=34))
    t,l=lantern([-.27,.03,.6],long=1); S.append(view('/tmp/x2.png',t,at=(-.2,-.08,.6),fov=40,lamp=dict(p=l,c=[1.9,1.2,.6]),light=.1,**N))
    S.append(view('/tmp/x3.png',torch(np.array([-.16,-.15,.42]),long=1),at=(-.16,-.13,.42),fov=30,light=.9,**N))
    S.append(view('/tmp/x4.png',torch(np.array([.16,-.15,.42]),right=True,long=0,skin='#a8754f'),at=(.16,-.13,.42),fov=30))
    d=unit([.42,.8,.4]); d=unit([.42,.8,.4]); up=unit([-.05,.82,-.55]); al=np.array([-.72,.2,.7]); al=unit(al-up*(al@up)); near=np.cross(al,up); near=near if near[2]<0 else -near
    bp=np.array([.025,-.085,.4]); hd=bp+near*.0245+al*.002-d*.07
    t,l=match(hd,d=d,long=1); S.append(view('/tmp/x5.png',box(bp,right=True,long=1)+t,at=(0,-.09,.4),fov=36))
    json.dump(S,open('s2.json','w'))
