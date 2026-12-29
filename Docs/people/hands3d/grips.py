from fit import *
LO={1:(-50,-50,-50,-15,-20),2:(-14,-5,0,0),3:(-8,-5,0,0),4:(-10,-5,0,0),5:(-18,-5,0,0),'wrist':(-45,-25,-15),'cup':0}
HI={1:(50,50,50,55,65),2:(14,92,100,55),3:(8,92,100,55),4:(10,92,100,55),5:(18,92,100,55),'wrist':(50,30,15),'cup':14}
SD=np.array([14]*5+[7,22,25,18]*4+[16,12,8,10])
def solve(name,B0,t0,start,extra,fore,wr=.35,turn=1.0,tries=1,wf=3,most=.9):
    lo,hi=flat(LO),flat(HI)+1e-3; p0=np.clip(flat(start),lo+1e-3,hi-1e-3); fore=unit(np.array(fore,float))
    def res(v,full=False):
        R=rot([1,0,0],v[0])@rot([0,1,0],v[1])@rot([0,0,1],v[2])@B0; t=v[3:6]*.01; ps=unflat(v[6:]); M=mats(ps); X=skin(ps); Y=X@R.T+t
        r=list(extra(X,Y,R,M))+list((v[6:]-p0)/SD*wr)+list(v[:3]*turn)+list((R@bone('lowerarm02')-fore)*wf)
        return (Y,R,t,ps) if full else np.array(r)
    v0=np.concatenate([np.zeros(3),np.array(t0)*100,p0])
    s=least_squares(res,v0,bounds=(np.concatenate([[-most]*3,[-40]*3,lo]),np.concatenate([[most]*3,[40]*3,hi])),max_nfev=45)
    Y,R,t,ps=res(s.x,True); print(name,round(s.cost,2),{k:np.round(x).tolist() for k,x in ps.items()},s.x[:6].round(2),'pads',{f:Y[PAD[f]].round(4).tolist() for f in PAD}); np.savez(name+'.npz',pose=flat(ps),R=R,t=t); return Y,R,t,ps
def basis(palm,y): p=unit(np.array(palm,float)); y=np.array(y,float); y=unit(y-p*(y@p)); return np.array([p,y,np.cross(p,y)]).T
def wrapped(X,Y,ax,at,r,lo,hi,fs):
    ax=unit(np.array(ax,float)); d=Y-np.array(at,float); s=d@ax; e=np.linalg.norm(d-np.outer(s,ax),axis=1)-r
    o=np.minimum(0,e)*((s>lo)&(s<hi))
    k=(o<-.0003); return e,o
def match():
    m=unit(np.array([.22,.95,.2])); g=unit(np.array([.6,-.05,.8])); g=unit(g-m*(g@m)); h=.0026
    def ex(X,Y,R,M):
        a,c=Y[PAD[1]],Y[PAD[2]]; r=[]
        r+=list((a+g*h+m*.002)*900)+list((c-g*h+m*.002)*900)
        r+=list((R@nail(M,1)+g)*2.0)+list((R@nail(M,2)-g)*2.0)
        r+=list(np.maximum(0,(Y[TIP[1]]@g)+h*.6)*500)+list(np.minimum(0,(Y[TIP[2]]@g)-h*.6)*500)
        r+=curled(X,(3,4,5)); return r
    st={1:(0,20,0,20,25),2:(0,45,50,25),3:(0,72,92,42),4:(0,76,95,45),5:(0,78,92,45)}
    solve('match',basis((.75,-.35,.35),(.25,.65,.75)),(-.05,-.07,-.06),st,ex,(.3,.55,.8))
def torch():
    ax=(0,0,1); r=TR=.0197
    def ex(X,Y,R,M):
        e,o=wrapped(X,Y,ax,(0,0,0),r,-.1,.035,None); q=[]
        q+=list(o*250)
        for f in (2,3,4,5):
            for j in (1,2,3):
                n=np.nonzero(W[:,A[f'finger{f}-{j}']]>.6)[0]; q.append((np.min(e[n])-.0002)*350)
        q.append((np.min(e[PALM])-.0002)*600)
        q.append((np.min(e[TIP[1]])-.0002)*500); q.append((Y[JR[2]].mean(0)[2]-.022)*200)
        q+=list((R@bdir(M,'finger1-3')-unit(np.array([.15,.1,1])))*1.5)
        return q
    st={1:(0,20,10,10,15),2:(0,50,55,35),3:(0,55,58,35),4:(0,58,60,35),5:(0,60,60,35)}
    solve('torch',basis((.55,.83,.1),(.75,-.5,.5)),(-.055,-.035,-.03),st,ex,(.42,.35,.84),wr=1.0,turn=.6)
JR={f:np.nonzero(W[:,A[f'finger{f}-1']]>.6)[0] for f in range(2,6)}
def lantern():
    ax=(1,0,0); at=(0,-.002,0); r=.0077
    def ex(X,Y,R,M):
        e,o=wrapped(X,Y,ax,at,r,-.045,.045,None); q=list(o*300)
        for f in (2,3,4,5):
            for j in (2,3):
                n=np.nonzero(W[:,A[f'finger{f}-{j}']]>.6)[0]; q.append((np.min(e[n])-.0002)*(350 if f in(3,4) else 200))
        q.append((Y[JR[3]].mean(0)[0]+.0-Y[JR[4]].mean(0)[0]*0-.010)*150)
        q+=curled(X,()); q.append((np.linalg.norm(Y[PAD[1]]-Y[MID2])-.004)*0)
        q.append((np.linalg.norm(Y[PAD[1]]-Y[MID2])-.006)*150); q+=list(np.minimum(0,np.linalg.norm(Y[TIP[1]][:,None]-Y[TIP[2]][None],axis=2).min(1)-.002)*200)
        return q
    st={1:(0,25,20,35,45),2:(0,62,88,42),3:(0,65,90,42),4:(0,68,90,42),5:(0,70,86,42)}
    solve('lantern',basis((0,-.75,-.65),(0,.6,.8)),(0,-.05,-.08),st,ex,(.25,.45,.85),wr=1.0,turn=.5)
MID2=int(np.argmin(np.linalg.norm(V-JT[A['finger2-2']]-np.array([0,0,-.008]),axis=1)))
def box():
    up=unit(np.array([.05,.82,-.55])); al=np.array([.72,.2,.7]); al=unit(al-up*(al@up)); near=np.cross(up,al); h=.008; w=.0225; L=.037
    if near[2]>0: near=-near
    def ex(X,Y,R,M):
        q=[]; u=Y@up; a=Y@al; n=Y@near
        ins=(np.abs(a)<L)&(np.abs(n)<w)&(np.abs(u)<h)
        pen=np.minimum.reduce([L-np.abs(a),w-np.abs(n),h-np.abs(u)]); q+=list(np.maximum(0,pen)*ins*300)
        p=Y[PAD[1]]; q+=[(p@up-h-.0003)*900,(p@al+.004)*250,(p@near+.001)*250]
        q+=list((R@nail(M,1)-up)*2)
        # the first finger along under the box, its thumb side against the bottom
        f=np.nonzero((W[:,A['finger2-2']]+W[:,A['finger2-3']])>.6)[0]; q.append((np.max(u[f])+h+.0003)*900)
        f2=np.nonzero(W[:,A['finger2-3']]>.6)[0]; q.append((np.max(u[f2])+h+.0003)*500)
        c=Y[f].mean(0); q+=[(c@near+.002)*250,(c@al-.004)*150]
        q+=list((R@bdir(M,'finger2-2')-unit(near*-.35+al*.9))*0)
        q+=curled(X,(3,4,5)); return q
    st={1:(0,15,0,15,20),2:(0,45,70,35),3:(0,70,90,42),4:(0,74,92,45),5:(0,76,90,45)}
    solve('box',basis(near*.9+al*-.05,al*.95+up*.1),np.array([-.04,-.05,.0]),st,ex,(.35,.5,.75))
if __name__=='__main__': globals()[sys.argv[1]]()
