import sys, os
os.environ['MH_ASSETS']='/tmp/mh/package/assets'
sys.path.insert(0,'/home/user/o-manager/Docs/people')
import mh, numpy as np
h=mh.Human()
V=h.body(1.0,muscle=0.62,weight=0.42,age='young')*0.1
names=h.bones
arm=[b for b in names if b.endswith('.L') and any(b.startswith(p) for p in('finger','metacarpal','wrist','lowerarm'))]
print(arm)
W=np.zeros((len(V),len(names)))
for v in range(len(V)):
    for k in range(h.w_off[v],h.w_off[v+1]): W[v,h.w_bone[k]]+=h.w_val[k]
W/=np.maximum(W.sum(1,keepdims=True),1e-9)
idx=[names.index(b) for b in arm]
share=W[:,idx].sum(1)
print(np.unique(h.regions,return_counts=True))
keepf=np.array([all(share[f]>0.5) and h.regions[f[0]]!=255 for f in h.faces])
fs=h.faces[keepf]; fu=h.face_uvs[keepf]
used=np.unique(fs); print(len(used),len(fs))
J={b:(h.joint(V,b+'____head'),h.joint(V,b+'____tail')) for b in arm if b+'____head' in h.joints}
for b,(a,c) in J.items(): print(b,a.round(4),c.round(4),round(np.linalg.norm(c-a),4))
hands=[t for t in h.targets if 'hand' in t or 'finger' in t]; print(hands[:60])
remap=-np.ones(len(V),int); remap[used]=np.arange(len(used))
np.savez('base.npz',V=V[used],F=remap[fs],FU=fu,UV=h.uvs,W=W[used][:,idx],arm=arm,JH=np.array([J[b][0] if b in J else [0]*3 for b in arm]),JT=np.array([J[b][1] if b in J else [0]*3 for b in arm]))
