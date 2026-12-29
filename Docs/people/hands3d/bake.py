"""One pose, made smooth: bake.py NAME -> out/NAME.npz (corners, normals, how much of the sky each sees)."""
import bpy, sys, numpy as np, math
from mathutils import Vector
from mathutils.bvhtree import BVHTree
import hand, fit
from hand import *
# the open end of the forearm drawn out towards the shoulder
from collections import Counter
def longer(V,F,FU,W,UVv,by=.24,rows=3):
    c=Counter(); 
    for q in F:
        q=[a for i,a in enumerate(q) if a not in q[:i]]
        for k in range(len(q)): c[tuple(sorted((q[k],q[(k+1)%len(q)])))]+=1
    d=-bone('lowerarm02'); V=list(V); W=list(W); F=[list(f) for f in F]; FU=[list(f) for f in FU]
    new={}; nf=[];nu=[]
    F0=[f for f in F]; U0=FU
    for q,u in zip(F0,U0):
        m=len(q)
        for k in range(m):
            a,b2=q[k],q[(k+1)%m]
            if a==b2 or c[tuple(sorted((a,b2)))]!=1: continue
            pa,pb=a,b2; ua,ub=u[k],u[(k+1)%m]
            for r in range(1,rows+1):
                for v in (a,b2):
                    if (v,r) not in new: new[v,r]=len(V); V.append(np.asarray(V[v])+d*by*r/rows); W.append(W[v])
                na,nb=new[a,r],new[b2,r]; nf.append([pb,pa,na,nb]); nu.append([ub,ua,ua,ub]); pa,pb=na,nb
    return np.array(V),np.array(F+nf),np.array(FU+nu),np.array(W)
V2,F2,U2,W2=longer(V,F,FU,W,UV)
ARM=(V2-JH[A['wrist']])@-bone('lowerarm02')
def smooth(X,level):
    m=bpy.data.meshes.new('h'); fs=[]; us=[]
    for f,u in zip(F2,U2):
        k=[i for i in range(4) if f[i] not in f[:i]]; fs.append([int(f[i]) for i in k]); us+= [int(u[i]) for i in k]
    m.from_pydata([tuple(map(float,v)) for v in X],[],fs); 
    l=m.uv_layers.new(name='u'); l.data.foreach_set('uv',UV[us].astype(np.float32).ravel())
    o=bpy.data.objects.new('h',m); bpy.context.scene.collection.objects.link(o); s=o.modifiers.new('s','SUBSURF'); s.levels=level; s.uv_smooth='PRESERVE_BOUNDARIES'; s.boundary_smooth='PRESERVE_CORNERS'
    e=o.evaluated_get(bpy.context.evaluated_depsgraph_get()).to_mesh(); n=len(e.vertices)
    P=np.zeros(n*3,np.float32); e.vertices.foreach_get('co',P); lv=np.zeros(len(e.loops),np.int32); e.loops.foreach_get('vertex_index',lv); uv=np.zeros(len(e.loops)*2,np.float32); e.uv_layers[0].data.foreach_get('uv',uv)
    assert len(e.loops)==4*len(e.polygons)
    bpy.data.objects.remove(o); return P.reshape(-1,3).astype(float),lv.reshape(-1,4),uv.reshape(-1,4,2)
def normals(P,Q):
    N=np.zeros_like(P); q=np.cross(P[Q[:,2]]-P[Q[:,0]],P[Q[:,3]]-P[Q[:,1]])
    for k in range(4): np.add.at(N,Q[:,k],q)
    return N/np.maximum(np.linalg.norm(N,axis=1,keepdims=True),1e-12)
if __name__=='__main__':
    n=sys.argv[1]; bpy.ops.wm.read_factory_settings(use_empty=True)
    if n=='rest': X=V2; R,t=np.eye(3),np.zeros(3)
    else: d=np.load(n+'.npz'); X=skin(fit.unflat(d['pose']),V2,W2); R,t=d['R'],d['t']
    P,Q,uv=smooth(X@R.T+t,2); N=normals(P,Q)
    # which way is out: the middle of the hand
    out=1 if np.sum(N*(P-P.mean(0)))>0 else -1; N*=out
    ao=np.ones(len(P))
    if n!='rest':
        T=[tuple(int(x) for x in q) for q in Q]; tree=BVHTree.FromPolygons([tuple(p) for p in P],T)
        rng=np.random.default_rng(1); K=40; g=(1+5**.5)/2; i=np.arange(K)+.5; zc=np.sqrt(1-i/K); r=np.sqrt(i/K); ph=2*np.pi*i/g
        D=np.c_[r*np.cos(ph),r*np.sin(ph),zc]
        far=np.nonzero((P-t)@R@bone('lowerarm02')*0+1)[0]; w=((P-t)@R)@bone('lowerarm02'); 
        for v in np.nonzero(w>-.06)[0]:
            nn=N[v]; a=np.array([1.,0,0]) if abs(nn[0])<.8 else np.array([0,1.,0]); x=unit(np.cross(a,nn)); y=np.cross(nn,x); o=Vector(P[v]+nn*.0006); h=0
            for dd in D@np.array([x,y,nn]):
                q=tree.ray_cast(o,Vector(dd),.05)[3]
                if q is not None: h+=1-(q/.05)*.75
            ao[v]=1-h/K
        # evened out a little
        for _ in range(2):
            s=np.zeros(len(P)); c=np.zeros(len(P))
            for a_,b_ in ((0,1),(1,2),(2,3),(3,0)):
                np.add.at(s,Q[:,a_],ao[Q[:,b_]]); np.add.at(c,Q[:,a_],1); np.add.at(s,Q[:,b_],ao[Q[:,a_]]); np.add.at(c,Q[:,b_],1)
            ao=.5*ao+.5*s/np.maximum(c,1)
    np.savez(f'out/{n}.npz',P=P,N=N,Q=Q,uv=uv,ao=ao,out=out); print(n,len(P),len(Q),out,ao.min())
