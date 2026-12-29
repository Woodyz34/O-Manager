"""The numbers of TvHandGrip.cs: where what a hand holds lies in the frame of the game's hand bone (G in gmap.py), in hand lengths,
and that thing's own inward, up and forward there."""
from fit import *
G=np.load('under.npz')['R']; l=np.linalg.norm(JH[A['finger3-1']])*1.9; f=lambda v:'new V3(%s)'%', '.join('%.4ff'%x for x in v)
print('handLen',l,'Sheet',np.load('under.npz')['s0']/l,'thumb')
m=unit(np.array([.22,.95,.2]))
for n in('torch','lantern','match'):
    d=np.load(n+'.npz'); Rw=mats(unflat(d['pose']))['wrist'][0]; Q=G@(d['R']@Rw).T; at=-Q@d['t']/l
    print(n,'at',f(at),'in',f(Q[:,0]),'up',f(Q[:,1]),'fwd',f(Q[:,2]),'match dir' if n=='match' else '',f(Q@m) if n=='match' else '')
