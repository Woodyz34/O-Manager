# Run in a folder with ap/<aporee id>.mp3 and src/ (sources in run-sounds-credits.md); writes out/*.ogg.
# Cuts the game's ambience and calls out of the downloaded recordings. Loops: tail crossfaded (equal power) into the head.
import subprocess,numpy as np,re,concurrent.futures as cf
R=44100
def rd(f,s,t,hp,ch):
    b=subprocess.run(['ffmpeg','-v','quiet','-ss',str(s),'-t',str(t),'-i',f,'-af',f'highpass=f={hp}','-ac',str(ch),'-ar',str(R),'-f','f32le','-'],capture_output=True).stdout
    return np.frombuffer(b,np.float32).reshape(-1,ch).copy()
def enc(x,name,q):
    subprocess.run(['ffmpeg','-v','error','-y','-f','f32le','-ar',str(R),'-ac',str(x.shape[1]),'-i','-','-c:a','libvorbis',*q,'-map_metadata','-1','out/'+name+'.ogg'],input=x.astype(np.float32).tobytes(),check=True)
def lufs(x):
    e=subprocess.run(['ffmpeg','-hide_banner','-f','f32le','-ar',str(R),'-ac',str(x.shape[1]),'-i','-','-af','ebur128','-f','null','-'],input=x.astype(np.float32).tobytes(),capture_output=True).stderr.decode()
    return float(re.findall(r'I:\s+(-?[\d.]+) LUFS',e)[-1])
def loop(f,s,L,name,br,I,hp,X=2):
    F=X*R; x=rd(f,s,L+X,hp,2); n=L*R; x=x[:n+F]
    t=np.linspace(0,np.pi/2,F)[:,None]
    y=x[F:].copy(); y[-F:]=y[-F:]*np.cos(t)+x[:F]*np.sin(t)
    y*=10**((I-lufs(y))/20); pk=np.abs(y).max()
    y=np.where(np.abs(y)>.7,np.sign(y)*(.7+.25*np.tanh((np.abs(y)-.7)/.25)),y)
    enc(y,name,['-b:a',br]); return f'{name} {len(y)/R:.1f}s peak {pk:.2f}'
def shot(f,s,L,name,hp,pk,fi,fo):
    x=rd(f,s,L,hp,1); a=int(fi*R);b=int(fo*R)
    x[:a]*=np.linspace(0,1,a)[:,None]; x[-b:]*=np.linspace(1,0,b)[:,None]**1.5
    x*=10**(pk/20)/np.abs(x).max(); enc(x,name,['-q:a','3']); return name
W,B,O,T,M='ap/49373_56277.mp3','ap/68236_79004.mp3','ap/44592_50687.mp3','ap/43984_50047.mp3','ap/15132_17655.mp3'
A='src/a_node_step_water.%d.ogg'
J=[(loop,'ap/58546_67176.mp3',182,56,'amb_birds','72k',-22,250),(loop,'ap/14433_16800.mp3',9,36,'amb_forest','56k',-20,70,6),
(loop,'ap/63000_72467.mp3',1,38,'amb_town','56k',-21,70,4),(loop,'ap/62974_72441.mp3',44,30,'amb_town_night','56k',-21,70,4),(loop,'src/stream.ogg',56,30,'amb_stream','72k',-21,90)]
J+=[(shot,W,102.2,3.1,'bird_1',1500,-4,.15,.5),(shot,W,129.3,3.2,'bird_2',1500,-4,.15,.5),(shot,B,228.1,3.,'bird_3',1200,-4,.15,.5),(shot,B,252.6,4.4,'bird_4',1200,-4,.15,.5),(shot,B,238.1,3.6,'bird_5',1200,-4,.15,.5),
(shot,T,8.9,8.6,'owl_1',300,-4,.1,.6),(shot,T,107.5,8.6,'owl_2',300,-4,.1,.6),(shot,T,225.,3.2,'owl_3',300,-4,.1,.5),
(shot,'src/a_woodpecker_peck.ogg',0,1.64,'woodpecker_1',100,-4,.01,.3),(shot,'src/a_dog_bark.ogg',0,1.25,'dog_1',150,-5,.01,.2)]
J+=[(shot,M,s,.32,f'squelch_{i+1}',90,-3,.008,.12) for i,s in enumerate((.06,.62,2.12,2.85))]
J+=[(shot,A%k,s,.42,f'splash_{i+1}',90,-3,.012,.24) for i,(k,s) in enumerate(((1,1.04),(1,1.57),(2,1.0),(3,1.42)))]
if __name__=='__main__':
    with cf.ThreadPoolExecutor(4) as p:
        for r in p.map(lambda j:j[0](*j[1:]),J): print(r)
