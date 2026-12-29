from skin import *
NAILS={1:(-.0067,.0074,.0123,.0257),2:(-.0059,.0048,.0109,.0259),3:(-.007,.0038,.0109,.0247),4:(-.0059,.005,.01255,.0271),5:(-.0045,.0039,.01155,.0202)}
free=np.zeros((S,S),np.float32); moon=free.copy(); fold=free.copy()
for f,(a,b2,vb,vt) in NAILS.items():
    n=f'finger{f}-3'; J=JH[A[n]]; dd=bone(n); b_=back(f); b_=unit(b_-dd*(b_@dd)); side=np.cross(dd,b_)
    q=X-J; v=q@dd; u=q@side; o=q-v[...,None]*dd; ok=(np.linalg.norm(o,axis=2)<.014)&(Nm@b_>.3)&(v<vt+.0004)
    hw=(b2-a)/2; c=(a+b2)/2
    # (Anders 2026-12-29, his own thumb) round corners at both ends, the nail ends short of the finger's tip, and all the white there is is a thin line along its end
    vt=vt-(.0008 if f==1 else .0008); hl=(vt-vb)/2; vv=(v-vb-hl)/hl; pw=np.where(vv<0,3.0,2.7)
    rad=(np.abs((u-c)/hw)**pw+np.abs(vv)**pw)**(1/pw); e=(1-rad)*min(hw,hl)
    m=soft((e+.0002)/.0005)*ok; nail=np.maximum(nail,m)
    fr=np.exp(-((e-.0002)/.00042)**2)*soft((vv-.35)/.35)*.75*m; free=np.maximum(free,fr)
    mo=soft((vb+(.0046 if f==1 else .0030)-v-(u-c)**2*75)/.0010)*m; moon=np.maximum(moon,mo*(1 if f==1 else .6))
    fold=np.maximum(fold,np.exp(-((e)/.00045)**2)*ok*(vv<.6))
    h+=ok*0
    h+= -m*0 + np.where(m>.5,(np.cos(u*2*np.pi/.0009+noise3(X,300,77)*3))*.0000022,0)
h=h*1.0; h=np.where(nail>.6,h*0+np.minimum(h,0)*.05+0,h); h-=fold*.00022
# slopes: how fast the height changes, a step on the picture being so many metres
du=np.linalg.norm(cv2.Sobel(X,-1,1,0,ksize=3)/8,axis=2); dv=np.linalg.norm(cv2.Sobel(X,-1,0,1,ksize=3)/8,axis=2)
du=np.clip(cv2.GaussianBlur(du,(0,0),6),5e-5,1e-3); dv=np.clip(cv2.GaussianBlur(dv,(0,0),6),5e-5,1e-3); print('metres a pixel',np.median(du[inside]),np.median(dv[inside]))
h=h.astype(np.float32); hx=cv2.Sobel(h,-1,1,0,ksize=3)/8/du; hy=-cv2.Sobel(h,-1,0,1,ksize=3)/8/dv        # (v goes up)
print('slope',np.percentile(np.abs(hx[inside]),[50,90,99]))
G=1.0; nx=np.clip(-hx*G,-.95,.95); ny=np.clip(-hy*G,-.95,.95)
rel=np.stack([nx*.5+.5,ny*.5+.5,nail],-1)
# the colour: MakeHuman's skin, cleaned of its own painted nails and dark finger ends, as a share of the middle
c=(col/255.0)**2.2; mn=(mean/255.0)**2.2; big=cv2.GaussianBlur(c.astype(np.float32),(0,0),3)
c=big/mn; l=c.mean(2,keepdims=True); c=c*(np.clip(l,.72,1.18)/l)
mott=(noise3(X,160,90)-.5)*.10+(noise3(X,520,91)-.5)*.07+(noise3(X,1700,92)-.5)*.06
c=c*(1+mott[...,None]*np.array([.6,1.1,1.2]))
hb=h-cv2.GaussianBlur(h,(0,0),7); cav=np.clip(1+hb*2600,.72,1.10)[...,None]; c=c*cav**np.array([.75,1.05,1.15])
warm=np.clip(red*.30+crease*.25+fold*.40,0,.8)[...,None]; c=c*(1-warm*np.array([.06,.24,.26]))
pn=(1+.02*(noise3(X,300,95)-.5)+.13*moon)*(1-free)+1.5*free
pn=np.repeat(pn[...,None],3,2)
c=c*(1-nail[...,None])+pn*nail[...,None]
out=np.clip(c*.62,0,1)**(1/2.2); palm8=np.clip(palm*(1-nail),0,1)
cv2.imwrite('out/HandSkin.png',np.uint8(np.dstack([out[:,:,::-1],palm8])*255+.5)); cv2.imwrite('out/HandRelief.png',np.uint8(rel[:,:,::-1]*255+.5))
cv2.imwrite('/tmp/t.jpg',np.hstack([cv2.resize(np.uint8(out[:,:,::-1]*255),(1000,1000)),cv2.resize(np.uint8(rel[:,:,::-1]*255),(1000,1000))]))
