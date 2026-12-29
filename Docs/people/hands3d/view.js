const http=require('http'),fs=require('fs'),path=require('path');const {chromium}=require('playwright');
(async()=>{const srv=http.createServer((q,r)=>{const f=path.join(__dirname,'web',q.url.slice(1));if(!fs.existsSync(f)){r.statusCode=404;return r.end();}r.setHeader('content-type',f.endsWith('.html')?'text/html':f.endsWith('.png')?'image/png':'application/octet-stream');r.end(fs.readFileSync(f));}).listen(0);
const b=await chromium.launch({args:['--use-angle=swiftshader','--enable-unsafe-swiftshader','--ignore-gpu-blocklist']});const p=await b.newPage();p.on('console',m=>console.log(m.text()));p.on('pageerror',e=>console.log('ERR',e.message));
await p.goto(`http://localhost:${srv.address().port}/v.html`);await p.evaluate('ready');
for(const v of JSON.parse(fs.readFileSync(process.argv[2]))){const d=await p.evaluate(o=>shot(o),v);fs.writeFileSync(v.out,Buffer.from(d.split(',')[1],'base64'));}
await b.close();srv.close();})();
