# Run in a folder with ap/<aporee number>.mp3 and src/ (sources in run-sounds-credits.md); writes out/*.ogg.
# Cuts the game's bird calls, owls, water and bog steps and the stream loop out of the downloaded recordings.
import subprocess,numpy as np,re,concurrent.futures as cf
R=44100
def rd(f,s,t,hp,ch,lp=None):
    b=subprocess.run(['ffmpeg','-v','quiet','-ss',str(s),'-t',str(t),'-i',f,'-af',f'highpass=f={hp}'+(f',lowpass=f={lp},lowpass=f={lp}' if lp else ''),'-ac',str(ch),'-ar',str(R),'-f','f32le','-'],capture_output=True).stdout
    return np.frombuffer(b,np.float32).reshape(-1,ch).copy()
def enc(x,name,q):
    subprocess.run(['ffmpeg','-v','error','-y','-f','f32le','-ar',str(R),'-ac',str(x.shape[1]),'-i','-','-c:a','libvorbis',*q,'-map_metadata','-1','out/'+name+'.ogg'],input=x.astype(np.float32).tobytes(),check=True)
def lufs(x):
    e=subprocess.run(['ffmpeg','-hide_banner','-f','f32le','-ar',str(R),'-ac',str(x.shape[1]),'-i','-','-af','ebur128','-f','null','-'],input=x.astype(np.float32).tobytes(),capture_output=True).stderr.decode()
    return float(re.findall(r'I:\s+(-?[\d.]+) LUFS',e)[-1])
def soft(y): return np.where(np.abs(y)>.7,np.sign(y)*(.7+.25*np.tanh((np.abs(y)-.7)/.25)),y)
# A loop: the tail is crossfaded (equal power) into the head
def loop(f,s,L,name,br,I,hp,X=2):
    F=X*R; x=rd(f,s,L+X,hp,2); n=L*R; x=x[:n+F]
    t=np.linspace(0,np.pi/2,F)[:,None]
    y=x[F:].copy(); y[-F:]=y[-F:]*np.cos(t)+x[:F]*np.sin(t)
    y*=10**((I-lufs(y))/20); enc(soft(y),name,['-b:a',br])
# Between the notes of a far-off cuckoo only hiss is left: turned down there
def gate(x):
    h=int(.02*R); k=np.ones(h)/h; e=20*np.log10(np.sqrt(np.convolve(x[:,0]**2,k,'same'))+1e-9)
    f=np.percentile(e,30); g=np.clip((e-f-4)/6,0,1); k=np.hanning(int(.12*R)); g=np.minimum(1,np.convolve(g,k/k.sum()*2,'same'))
    return x*(.04+.96*g)[:,None]
def shot(f,s,L,name,hp,fi,fo,lp=None,pk=-4,rms=None):
    x=rd(f,s,L,hp,1,lp); x=gate(x) if lp else x; a=int(fi*R);b=int(fo*R)
    x[:a]*=np.linspace(0,1,a)[:,None]; x[-b:]*=np.linspace(1,0,b)[:,None]**1.5
    if rms is None: x*=10**(pk/20)/np.abs(x).max()
    else:   # a step: the loudest 60 ms to one level, whatever its clicks peak at
        h=int(.06*R); e=max(np.sqrt((x[i:i+h]**2).mean()) for i in range(0,len(x)-h,h//4)); x=soft(x*10**(rms/20)/e)
    enc(x,name,['-q:a','3'])
J=[(loop,'src/stream.ogg',56,30,'amb_stream','72k',-21,90)]
def birds(name,rec,hp,segs,lp=None,fo=.45):
    for i,(s,L) in enumerate(segs): J.append((shot,f'ap/{rec}.mp3',max(0,s-.15),L+.15+fo,f'{name}_{i+1}',hp,.12,fo,lp))
birds('bird_blackbird','27735_31967',1200,[(18.56,2.92),(32.74,2.74),(108.82,3.08),(144.84,3.42),(152.14,3.74)])
birds('bird_robin','45005_51135',1800,[(21.98,1.76),(31.48,2.98),(44.8,2.14),(66.18,3.08)])
birds('bird_wren','27784_32017',2500,[(7.24,4.72),(18.04,4.84),(69.58,4.44)])
birds('bird_chaffinch','35990_41274',1800,[(8.6,1.62),(14.9,1.6),(29.26,2.06),(34.22,2.08)])
birds('bird_willowwarbler','27850_32096',2000,[(61.58,2.58),(81.02,2.38),(103.52,3.38),(208.34,2.46)])
birds('bird_woodwarbler','49373_56277',2500,[(81.1,2.4),(102.54,2.2),(129.66,2.34)])
birds('bird_blackcap','68236_79004',1200,[(228.38,2.16),(238.42,2.8),(252.92,3.62),(265.66,2.7)])
birds('bird_songthrush','54486_62318',1500,[(2.18,3.04),(69.75,1.5),(92.66,3.18)])
birds('owl_male','43984_50047',300,[(9.1,7.7),(107.74,7.6),(219.96,7.7)])
birds('owl_female','52802_60322',700,[(67.6,1.74),(119.76,.96),(155.3,1.26)])
J.append((shot,'src/a_woodpecker_peck.ogg',0,1.64,'bird_woodpecker_1',100,.01,.3))
W,G,M='ap/43750_49804.mp3','ap/17617_20495.mp3','ap/15132_17655.mp3'
for i,s in enumerate((53.5,55.5,57.22,57.62,62.4,64.42,67.62)): J.append((shot,W,s,.46,f'splash_{i+1}',200,.008,.2,None,0,-13))
for i,(f,s) in enumerate(((G,4.95),(G,5.97),(G,7.2),(G,14.38),(G,17.17),(G,18.2),(M,.06),(M,.62),(M,2.12))): J.append((shot,f,s,.34,f'squelch_{i+1}',110,.008,.13,None,0,-13))
birds('bird_cuckoo','44137_50206',450,[(10.6,5.6),(84.82,5.8)],1100)
J.append((shot,'ap/13560_15816.mp3',17.5,4.8,'bird_cuckoo_3',450,.12,.4,1100))
if __name__=='__main__':
    import os; os.makedirs('out',exist_ok=True)
    with cf.ThreadPoolExecutor(4) as p: list(p.map(lambda j:j[0](*j[1:]),J))
