import json,math,numpy as np
def unit(v): v=np.array(v,float); return v/np.linalg.norm(v)
def mapped(right=False,skin='#e6b590',long=1,both=False,sleeve='#3a6ea5',cuff='#24476e'):
    s=1 if right else -1; H=[s*.077,-.0815,0]; t=[]
    a=math.radians(10); g=dict(rx=0)
    def w(p): x,y,z=p; return [x,-.012+y*math.cos(a)-z*math.sin(a),.285+y*math.sin(a)+z*math.cos(a)]
    # (turned 10 degrees about x: y goes away)
    base=dict(rx=10,p=[0,-.012,.285]); hb=dict(rx=10,p=w(H)); ob=dict(rx=10,p=w([-H[0],H[1],0]))
    hs=dict(k='hand',n='map',right=right,skin=skin,long=long,sleeve=sleeve,cuff=cuff,**hb); ho=dict(hs,right=not right,**ob)
    t+=[dict(hs,cut=-1)]+([dict(ho,cut=-1)] if both else [])
    t+=[dict(k='quad',r=[-.156,.156,-.171,.171],c=[.93,.91,.85],**base),dict(k='quad',t='map',r=[-.15,.15,-.165,.165],**base)]
    mm=.0017; ox=-s*0
    def pic(n,x0,y0,ww,hh,rot=0):
        x0,y0=(x0-30.5)*mm,(y0+9)*mm; r=[x0,x0+ww*mm,y0,y0+hh*mm]
        if right: r=[-r[1],-r[0],r[2],r[3]]
        return dict(k='quad',t=n,r=r,z=-.0015,mx=right,rot=rot,**hb)
    t+=[pic('CompassPlate',-13,-34,63,72),pic('CompassCapsule',30.5-33*.65,-9-33*.65,33*1.3,33*1.3),pic('CompassNeedle',30.5-3.5,-9-14,7,28,.35)]
    sh=lambda b,r:dict(k='quad',t='HandShadow',r=[-.079,.05,-.0895,.09] if not r else [-.05,.079,-.0895,.09],uv=[.051/.18,1,.0405/.22,1],mx=r,z=-.0017,**b)
    t+=[sh(hb,right),dict(hs,cut=1),dict(hs,strap=1)]+([sh(ob,not right),dict(ho,cut=1)] if both else [])
    return t
if __name__=='__main__':
    S=[dict(out='/tmp/w1.png',w=1600,h=900,fov=62,**{'from':[0,0,0]},at=[0,0,1],things=mapped()),
       dict(out='/tmp/w2.png',w=1200,h=1000,fov=30,**{'from':[0,0,0]},at=[-.09,-.085,.285],things=mapped())]
    json.dump(S,open('s1.json','w'))
