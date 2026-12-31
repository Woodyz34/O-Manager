import re,sys,subprocess,os,tempfile
D=sys.argv[1]; H=os.path.dirname(os.path.abspath(__file__)); bad=0
for f in sys.argv[2:]:
    s=open(f'{D}/{f}',encoding='utf-8-sig').read()
    m=re.search(r'CGPROGRAM(.*?)ENDCG',s,re.S); lead=s[:m.start(1)].count('\n')
    t=tempfile.mkdtemp(); src=f'{t}/{f}'
    open(src,'w').write('\n'*lead+re.sub(r'#pragma[^\n]*','',m.group(1)))
    r=subprocess.run(['cpp','-undef','-nostdinc','-include',H+'/stub.h','-I',D,src],capture_output=True,text=True)
    # own map of lines: (file, line) of each line of the expanded text
    out=[];where=[];cur=('?',1)
    for l in r.stdout.split('\n'):
        k=re.match(r'# (\d+) "([^"]*)"',l)
        if k: cur=(os.path.basename(k[2]),int(k[1])); continue
        out.append(l); where.append(cur); cur=(cur[0],cur[1]+1)
    e=f'{t}/x.hlsl'; open(e,'w').write('\n'.join(out))
    p=subprocess.run(['/tmp/shader_parse/mj',e],capture_output=True,text=True)
    print(f, 'OK' if p.returncode==0 else 'FAILED')
    for l in p.stdout.split('\n')[:6]:
        k=re.match(r'.*?:(-?\d+): (.*)',l)
        if k: n=int(k[1]); w=where[n-1] if 0<n<=len(where) else ('?',0); print('  ',w[0],w[1],k[2],'>>',out[n-1].strip()[:110] if 0<n<=len(out) else '')
    bad|=p.returncode
sys.exit(bad)
