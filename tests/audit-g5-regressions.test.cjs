const test=require('node:test'),assert=require('node:assert/strict'),path=require('node:path'),cp=require('node:child_process');
test('G5 isolated pure regression fixtures (no installed program or hardware IO)',()=>{
 const f=path.join(__dirname,'audit-g5-fixtures.ps1');
 const run=(shell)=>cp.spawnSync(shell,['-NoProfile','-NonInteractive','-ExecutionPolicy','Bypass','-File',f],{encoding:'utf8',windowsHide:true,timeout:90000});
 let r=run('pwsh');
 if(r.error&&r.error.code==='ENOENT') r=run('powershell.exe');
 assert.equal(r.error,undefined,r.error?.message);
 assert.equal(r.status,0,r.stdout+'\n'+r.stderr);
 assert.match(r.stdout,/G5 fixture total=2[0-9]/);
});

