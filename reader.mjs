/* Incremental local rollouts. No text, raw identifiers or commands leave this process. */
import fs from 'node:fs';
import path from 'node:path';
import os from 'node:os';
import {createHash} from 'node:crypto';
import {DatabaseSync} from 'node:sqlite';
import {pathToFileURL} from 'node:url';
import {DshEvents} from './dsh-events.mjs';
const id = v=>createHash('sha256').update(String(v)).digest('hex').slice(0,20);
const MIN=60000, ASK=new Set(['request_user_input','request_user_input_async','request_permissions','ask_user_question','exit_plan_mode']);
const startRequests=new Set(['exec_approval_request','apply_patch_approval_request','request_permissions','request_user_input','elicitation_request','approval_requested']);
const endRequests=new Set(['approval_decision','approval_decided','exec_command_begin','exec_command_end','patch_apply_end','request_user_input_response','server_request_resolved']);
const benign=new Set(['aborted','cancelled','canceled','stopped','interrupted','user_canceled','user_cancelled']);
class Session {
  constructor(file,app) {
    this.file=file; this.app=app; this.session=path.basename(file); this.offset=0;
    this.pending=new Set(); this.turn=''; this.phase=''; this.last=0; this.retry=0; this.progress=0;
    if (app===1) this.log=new DshEvents(file);
  }
  start(key,t) {
    this.turn=String(key??t); this.began=this.last=this.progress=t; this.phase='working';
    this.retry=0; this.pending.clear(); this.question=false;
  }
  finish(key,t,phase,out) {
    if(!this.turn || (key!=null && this.turn!==String(key)))return;
    if(phase==='done')out.push({app:this.app,session:id(this.session),key:id([this.app,this.session,this.turn,this.began].join('/')),at:t,duration:Math.max(0,t-this.began)});
    this.turn=''; this.phase=phase==='error'?'error':''; this.last=t;
    this.retry=0;this.pending.clear();this.question=false;
  }
  codex(e,out) {
    const p=e.payload??{}, kind=e.type, typ=p.type, t=Date.parse(e.timestamp);
    if(kind==='session_meta') {
      this.session=p.id||p.session_id||this.session;
      this.skip=!!p.source?.subagent || ['exec','subagent','review'].includes(p.source);
      return;
    }
    if(!Number.isFinite(t))return;
    if(kind==='event_msg' && (typ==='task_started'||typ==='turn_started')) {this.start(p.turn_id,t);return;}
    if(!this.turn || (p.turn_id && this.turn!==String(p.turn_id)))return;
    this.last=Math.max(this.last,t);
    const call=p.call_id??p.id;
    if(kind==='response_item') {
      if(typ==='function_call'||typ==='custom_tool_call') {
        this.progress=t;
        if(ASK.has(p.name)){
          if(p.name==='request_user_input_async')this.question=true;
          else this.pending.add(call??'?');
        }
      } else if(typ==='function_call_output'||typ==='custom_tool_call_output')this.pending.delete(call);
      else if(typ==='message' && p.role==='assistant')this.progress=t;
      return;
    }
    if(kind!=='event_msg')return;
    if(['turn_aborted','turn_failed','task_complete','turn_completed'].includes(typ)){
      let result=typ==='turn_aborted'||benign.has(p.status)||benign.has(p.reason)?'cancel':
        p.error||typ==='turn_failed'||p.status==='failed'?'error':'done';
      this.finish(p.turn_id,t,result,out);
    }else if(startRequests.has(typ))this.pending.add(call??'?');
    else if(endRequests.has(typ)){
      if(call==null)this.pending.clear();else this.pending.delete(call);
    }else if(['stream_error','retry','retry_started','error'].includes(typ))this.retry=t;
    else if(typ==='item_completed') {
      const it=p.item??{};
      if(it.type==='UserMessage'||it.type==='userMessage'){this.question=false;this.pending.clear();}
      if(['AgentMessage','agentMessage','Reasoning','reasoning'].includes(it.type)){
        this.progress=t;if(it.questions?.length)this.question=true;
      }
      if(['CommandExecution','FileChange','McpToolCall'].includes(it.type))this.pending.delete(it.id);
    }else if(typ==='user_message'){this.question=false;this.pending.clear();}
    else if(typ==='agent_message'||typ==='agent_reasoning')this.progress=t;
  }
  dsh(e,out) {
    if(e.type==='session'){
      this.session=e.id||this.session;
      this.skip=Number(e.delegationDepth)>0 || !!e.parentSession && /delegat|subagent/i.test(String(e.origin));
      return;
    }
    const t=Number(e.time), d=e.data??{};
    if(!Number.isFinite(t))return;
    if(e.type==='turn/start'){this.start(d.turn,t);return;}
    if(!this.turn)return;
    this.last=Math.max(this.last,t);
    switch(e.type){
      case 'turn/end': {
        const k=d.reason?.kind;
        this.finish(d.turn,t,k==='completed'?'done':benign.has(k)||!k?'cancel':'error',out);break;
      }
      case 'approval/asked': if(d.id)this.pending.add(d.id); break;
      case 'approval/decided': this.pending.delete(d.id); break;
      case 'tool/call': if(ASK.has(d.name))this.pending.add(d.callId??'?');break;
      case 'tool/result': this.pending.delete(d.toolCallId??d.message?.toolCallId);this.pending.delete('?');break;
      case 'llm/retry': case 'llm/retry-started': this.retry=t;break;
      case 'assistant/message':this.progress=t;break;
    }
  }
  read(size,out) {
    if(this.skip || this.offset===size)return;
    if(this.log){
      for(const e of this.log.readTo(size)){this.dsh(e,out);if(this.skip)break;}
      this.offset=this.log.offset;return;
    }
    const fd=fs.openSync(this.file,'r');
    try{
      let pos=this.offset,tail=Buffer.alloc(0);
      while(!this.skip && pos<size){
        const buf=Buffer.allocUnsafe(Math.min(512*1024,size-pos));
        const count=fs.readSync(fd,buf,0,buf.length,pos);
        if(!count)break;
        pos+=count;
        const block=tail.length?Buffer.concat([tail,buf.subarray(0,count)]):buf.subarray(0,count);
        let a=0,b;
        while((b=block.indexOf(10,a))>=0){
          const line=block.subarray(a,b);a=b+1;this.offset=pos-(block.length-a);
          const prefix=line.subarray(0,230).toString('utf8');
          if(!/["]type["]\s*:\s*"(event_msg|session_meta|response_item)"/.test(prefix))continue;
          if(prefix.includes('"response_item"') && !/(function_call|custom_tool_call|message)/.test(prefix))continue;
          if(prefix.includes('"item_completed"') && /"(CommandExecution|ImageView|FileChange|McpToolCall)"/.test(prefix) && !this.pending.size)continue;
          try {this.codex(JSON.parse(line.toString('utf8')),out);} catch {}
          if(this.skip)break;
        }
        tail=block.subarray(a);
      }
    } finally{fs.closeSync(fd);}
  }
  view(now,approval) {
    if(!this.phase || now<this.last-60000)return null;
    let v=this.phase;
    if(this.turn && (this.question||this.pending.size||approval)) v='waiting';
    else if(this.turn && this.retry>this.progress && now-this.retry<5*MIN) v='error';
    const age=now-this.last;
    if(age>(v==='waiting'?30:20)*MIN)return null;
    return {app:this.app,session:id(this.session),key:id(this.turn||this.last),phase:v,at:this.last};
  }
}

class Extra {
  constructor(root){this.root=root;this.pending=new Map();this.reopen=0;this.cursor=0;this.health='missing';}
  poll(now,entries) {
    if(!this.db && now<this.reopen)return;
    try {
      if(!this.db){
        const file=fs.readdirSync(this.root).filter(f=>/^logs_\d+\.sqlite$/.test(f)).sort((a,b)=>parseInt(b.slice(5))-parseInt(a.slice(5)))[0];
        if(!file){this.reopen=now+30000;return;}
        this.db=new DatabaseSync(path.join(this.root,file),{readOnly:true,timeout:100});
        this.db.exec('PRAGMA query_only=ON;PRAGMA busy_timeout=100;');
        this.cursor=this.db.prepare('select coalesce(max(id),0) as n from logs where ts < ?').get(Math.floor(now/1000)-300).n;
        this.head=this.db.prepare('SELECT coalesce(max(id),0) AS n FROM logs');
        this.select=this.db.prepare("SELECT ts*1000+ts_nanos/1000000 AS t,thread_id AS sid,"+
          "CASE WHEN target='codex_core::responses_retry' AND feedback_log_body LIKE '%retrying%' THEN 1 "+
          "WHEN target='codex_core::stream_events_utils' AND feedback_log_body LIKE '%ToolCall:%' THEN 2 "+
          "WHEN target='codex_app_server::outgoing_message' AND (feedback_log_body LIKE '%/requestApproval%' OR feedback_log_body LIKE '%/requestUserInput%') THEN 3 "+
          "WHEN target='codex_app_server::outgoing_message' AND (feedback_log_body LIKE 'app-server event: serverRequest/resolved%' OR feedback_log_body LIKE '<- response for %') THEN 4 END AS action "+
          "FROM logs WHERE id>? AND id<=? AND target IN ('codex_core::responses_retry','codex_core::stream_events_utils','codex_app_server::outgoing_message') ORDER BY id");
      }
      const end=this.head.get().n;
      if(end<this.cursor)this.cursor=0;
      if(end>this.cursor){
        for(const row of this.select.iterate(this.cursor,end)) {
          const s=entries.get(row.sid);
          if(row.action===4){this.pending.delete(row.sid);this.pending.delete(null);}
          if(row.action===3)this.pending.set(row.sid,row.t);
          if(!s?.turn||row.t<s.began)continue;
          if(row.action===1)s.retry=Math.max(s.retry,row.t);
          if(row.action===2)s.progress=Math.max(s.progress,row.t);
        }
        this.cursor=end;
      }
      this.health='ok';
    } catch {this.close();this.reopen=now+10000;this.health='degraded';}
    for(const [sid,t] of this.pending)if(now-t>30*MIN||sid&&!entries.get(sid)?.turn)this.pending.delete(sid);
  }
  close(){try{this.db?.close();}catch{}this.db=null;}
}

export class Reader {
  constructor(home=os.homedir(), start=Date.now()) {
    this.roots=[path.join(home,'.codex','sessions'),path.join(home,'.dsh','sessions')];
    this.index=new Map();this.start=start;this.walk=0;this.extra=new Extra(path.dirname(this.roots[0]));
    this.seen=new Map();this.exists=[false,false];this.bad=0;
  }
  scan(now=Date.now()) {
    let out=[],active=[],bad=0;
    if(now>=this.walk){
      this.walk=now+1500;
      const paths=new Set();
      this.roots.forEach((root,app)=>{
        this.exists[app]=fs.existsSync(root);
        if(!this.exists[app])return;
        try {
          for(const rel of fs.readdirSync(root,{recursive:true})){
            if(app===0?!/(^|[\\/])rollout-[^\\/]+\.jsonl$/.test(rel):!rel.endsWith('.jsonl.zstd'))continue;
            const file=path.join(root,rel);paths.add(file);
            if(!this.index.has(file))this.index.set(file,new Session(file,app));
          }
        }catch{bad++;}
      });
      for(const f of this.index.keys())if(!paths.has(f))this.index.delete(f);
    }
    const entries=new Map();
    for(let [f,s] of this.index){
      try{
        const st=fs.statSync(f);
        if(st.size<s.offset){s=new Session(f,s.app);this.index.set(f,s);}
        if(s.offset===0 && st.mtimeMs<now-48*60*MIN && st.size>0){
          if(s.oldSize===undefined)s.oldSize=st.size;
          if(s.oldSize===st.size)continue;
        }
        s.read(st.size,out);
        if(!s.skip && s.app===0 && s.turn)entries.set(s.session,s);
      }catch{bad++;}
    }
    this.extra.poll(now,entries);
    const last=[...entries.values()].sort((a,b)=>b.last-a.last)[0];
    for(const s of this.index.values()){
      if(s.skip)continue;
      const ask=s.app===0 && s.turn && ((this.extra.pending.get(s.session)||0)>=s.began || (s===last && (this.extra.pending.get(null)||0)>=s.began));
      const row=s.view(now,ask);
      if(row && !(row.phase==='error'&&!s.turn&&row.at<this.start))active.push(row);
    }
    for(const [key,t] of this.seen)if(now-t>90000)this.seen.delete(key);
    const done=out.filter(e=>{
      if(e.at<this.start||e.at<now-15000||e.at>now+1000||this.seen.has(e.key))return false;
      this.seen.set(e.key,now);return true;
    }).sort((a,b)=>a.at-b.at);
    return {at:now,active,done,exists:this.exists,log:this.extra.health,bad};
  }
}

if(process.argv[1] && import.meta.url===pathToFileURL(process.argv[1]).href){
  const r=new Reader();
  const once=process.argv.includes('--once');
  process.stdout.on('error',()=>process.exit(0));
  function go(){
    try {const msg=r.scan();process.stdout.write(JSON.stringify(msg)+'\n');}
    catch {process.stdout.write(JSON.stringify({error:true,at:Date.now()})+'\n');}
    if(once)r.extra.close();else setTimeout(go,380);
  }
  go();
}
