"""Draws the hands as the game does (the shader's own shading, turned into GLSL): python3 view.py scenes.json"""
import numpy as np, json, re, sys, subprocess, os
R='/home/user/o-manager/Assets/Resources/'
s=open(R+'Shaders/RunHand.shader').read(); s=s[s.index('//<shade')+8:s.index('//shade>')]
for a,b in (('float3','vec3'),('float2','vec2'),('float4','vec4'),('half4','vec4')): s=s.replace(a,b)
s=re.sub(r'\bfrac\(','fract(',s); s=re.sub(r'\blerp\(','mix(',s); s=re.sub(r'\bsaturate\(','sat(',s)
s=s.replace('vec3 lit = sat((dot(n, sun) + soft) / (1.0 + soft));','vec3 lit = sat((vec3(dot(n, sun)) + soft) / (1.0 + soft));')
open('web/shade.glsl','w').write('float sat(float x){return clamp(x,0.,1.);} vec3 sat(vec3 x){return clamp(x,0.,1.);}\n'+s)
v=np.load('out/view.npz'); names=['map','match','box','torch','lantern','ball','flat']; b=bytearray(); info={}
def put(k,a): info[k]=[len(b),a.size]; b.extend(a.tobytes()); b.extend(b'\0'*(-len(b)%4))
put('uv',v['uv'].astype('<f4')); put('arm',v['arm'].astype('<f4')); put('tri',v['tri'].astype('<u4'))
for n in names:
    for k in 'PNA': put(n+k,v[n+k].astype('<f4'))
for k in ('SP','SN','SU'): put(k,v[k].astype('<f4'))
put('ST',v['ST'].astype('<u4'))
open('web/d.bin','wb').write(b); json.dump(info,open('web/info.json','w'))
import shutil
for f in ('HandSkin','HandRelief','HandShadow'): shutil.copy(f'out/{f}.png','web/')
for f in ('CompassPlate','CompassCapsule','CompassNeedle'): shutil.copy(R+f'Hands/{f}.png','web/')
if not os.path.exists('web/map.png'):
    import cv2; M=cv2.imread('/home/user/o-manager/MapPictures/illern/picture.png'); cv2.imwrite('web/map.png',cv2.resize(M[2700:4152,3900:5220],None,fx=1.5,fy=1.5,interpolation=cv2.INTER_CUBIC))
subprocess.run(['node','view.js',sys.argv[1]],check=True)
