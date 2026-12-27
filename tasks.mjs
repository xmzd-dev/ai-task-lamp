import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import assert from 'node:assert/strict';
import {zstdCompressSync} from 'node:zlib';
import {Reader} from './reader.mjs';
const home=fs.mkdtempSync(path.join(os.tmpdir(),'lamp-check-'));
const c=path.join(home,'.codex','sessions'), d=path.join(home,'.dsh','sessions');
for(const v of [c,d])fs.mkdirSync(v,{recursive:true});
const start=Date.now();
const r=new Reader(home,start);
let n=0;
const cf=id=>path.join(c,'rollout-'+id+'.jsonl');
function codex(id,at,type,more={}){
 const row={timestamp:new Date(start+at).toISOString(),type:type==='meta'?'session_meta':'event_msg',
 payload:type==='meta'?{id,source:'vscode',...more}:{type,turn_id:id,...more}};
 fs.appendFileSync(cf(id),JSON.stringify(row)+'\n');
}
function dsh(at,type,data={},id='main'){
 const row=type==='session'?{type,id,...data}:{time:start+at,type,data};
 fs.appendFileSync(path.join(d,id+'.jsonl.zstd'),zstdCompressSync(Buffer.from(JSON.stringify(row)+'\n')));
}
function expect(ms,acts,success){
 const result=r.scan(start+ms);
 assert.deepEqual(result.active.map(v=>v.app+v.phase).sort(),acts.split(',').filter(Boolean).sort());
 assert.deepEqual(result.done.map(x=>x.app),success);assert.equal(result.bad,0);n++;
}
for(const name of ['A','B','C','D'])codex(name,0,'meta');
codex('A',-100,'task_started');codex('A',-10,'task_complete');
codex('child',0,'meta',{source:{subagent:{other:'agent'}}});
codex('child',3,'task_started');
dsh(0,'session');dsh(0,'session',{delegationDepth:1},'child');
dsh(20,'turn/start',{turn:1},'child');
expect(20,'',[]);
codex('A',30,'task_started');codex('B',33,'task_started');dsh(40,'turn/start',{turn:10});
expect(66,'0working,0working,1working',[]);
codex('A',71,'task_complete');codex('child',75,'task_complete');dsh(70,'approval/asked',{id:'k'});
expect(101,'0working,1waiting',[0]);
codex('A',71,'task_complete');dsh(130,'approval/decided',{id:'k'});
expect(150,'0working,1working',[]);
codex('B',160,'turn_aborted');dsh(181,'turn/end',{turn:10,reason:{kind:'completed'}});
dsh(190,'turn/start',{turn:11});dsh(224,'turn/end',{turn:11,reason:{kind:'completed'}});
codex('C',163,'task_started');codex('C',212,'task_complete');
expect(260,'',[1,0,1]);
codex('A',280,'task_started');codex('A',300,'exec_approval_request',{call_id:'foo'});
dsh(301,'turn/start',{turn:12});dsh(330,'llm/retry');
expect(360,'0waiting,1error',[]);
codex('A',370,'approval_decision',{call_id:'foo'});dsh(390,'assistant/message');
expect(401,'0working,1working',[]);
codex('D',420,'task_started');codex('D',442,'turn_failed');dsh(456,'turn/end',{turn:12,reason:{kind:'aborted'}});
expect(480,'0error,0working',[]);
codex('A',510,'task_complete');expect(540,'0error',[0]);
codex('D',570,'task_started');expect(600,'0working',[]);
expect(1220000,'',[]);
fs.unlinkSync(cf('D'));expect(1222100,'',[]);
r.extra.close();
for(const dir of [c,d]){
 for(const name of fs.readdirSync(dir))fs.unlinkSync(path.join(dir,name));
 fs.rmdirSync(dir);fs.rmdirSync(path.dirname(dir));
}
fs.rmdirSync(home);
console.log(n,'incremental multi-session snapshots passed');
