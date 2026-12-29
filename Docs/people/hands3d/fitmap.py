from fit import *
import poses
p0=flat(poses.P['map'])
def frame(v):  # hand frame -> map frame
    return rot([1,0,0],v[0])@rot([0,1,0],v[1])@rot([0,0,1],v[2])@B0
# palm to the right and a little away, fingers up, thumb's side to the eyes (map frame as Unity: x right, y up, z away)
pn=unit(np.array([.93,.0,.36])); yy=np.array([.06,1.,.12]); yy=unit(yy-pn*(yy@pn)); B0=np.array([pn,yy,np.cross(pn,yy)]).T
TD=unit(np.array([np.sin(np.radians(19)),np.cos(np.radians(19)),.12]))
lo=flat({1:(-45,-45,-45,-15,-25),2:(-12,20,0,0),3:(-8,20,0,0),4:(-8,20,0,0),5:(-15,20,0,0),'wrist':(-25,-20,-10),'cup':0}); hi=flat({1:(45,45,45,40,40),2:(12,88,60,35),3:(8,88,60,35),4:(8,88,60,35),5:(15,88,60,35),'wrist':(35,25,10),'cup':10})+1e-3
p0=np.clip(p0,lo+1e-3,hi-1e-3)
def res(v,full=False):
    a=v[:3]; t=v[3:6]*.01; q=v[6:]; ps=unflat(q); M=mats(ps); X=skin(ps); R=frame(a); Y=X@R.T+t
    r=[]
    pad=Y[PAD[1]]; r+=list((pad-np.array([-.031,.064,0]))*np.array([500,500,900]))
    r+=list((R@bdir(M,'finger1-3')-TD)*4); r+=list((R@bdir(M,'finger1-2')-unit(TD+[0.0,0,.10]))*3)
    r+=list((R@nail(M,1)-np.array([-.12,.0,-.99]))*3)
    r+=list(np.maximum(0,Y[TIP[1],2])*600)
    for f in (2,3,4,5):
        r.append((Y[PAD[f],2]-.0008)*600); r+=list(np.minimum(0,Y[TIP[f],2]-.0006)*300)
        r+=list((R@bdir(M,f'finger{f}-3')-unit(np.array([1,.25-.05*f,-.05])))*.8)
    r+=list((q-p0)/np.array([14]*5+[8,25,25,18]*4+[12,12,8,10])*.35)
    r+=list((R@bone('lowerarm02')-unit(np.array([.02,.95,.3])))*5); r+=list(a*1.0)
    return (r,Y,R,t,ps) if full else np.array(r)
v0=np.concatenate([np.zeros(3),[-7,-9,1],p0]); 
s=least_squares(res,v0,bounds=(np.concatenate([[-.6]*3,[-30]*3,lo]),np.concatenate([[.6]*3,[30]*3,hi])),max_nfev=60)
r,Y,R,t,ps=res(s.x,True); print(s.cost,{k:np.round(x,1) for k,x in ps.items()},s.x[:6].round(3)); print('pads',{f:Y[PAD[f]].round(4) for f in PAD}, 'fore',(R@bone('lowerarm02')).round(2))
np.savez('map.npz',pose=flat(ps),R=R,t=t)
