// Windows integration acceptance. Only the specified managed game cache is shared with B.
'use strict';
const fs=require('node:fs/promises'), path=require('node:path'), os=require('node:os');
const {spawn,execFileSync}=require('node:child_process');
const crypto=require('node:crypto'), net=require('node:net'), assert=require('node:assert/strict');
const {example}=require('./examples/portable-project.cjs');
const wait=ms=>new Promise(r=>setTimeout(r,ms));
async function session(build,data,project,action) {
  const token=crypto.randomBytes(32).toString('hex');
  const child=spawn(path.join(build,'GSS.exe'),['--project',project,'--remote-debugging-port=0'],{
    windowsHide:true,stdio:['ignore','pipe','pipe'],env:{...process.env,CREATOR_LIBRARY_DIR:data,CREATOR_CONTROL_HIDDEN:'1',CREATOR_TEST_INSTANCE:'1',CREATOR_CONTROL_TOKEN:token,CREATOR_CONTROL_PORT:'0'}});
  let log='',port,debug;
  function output(b) {
    log=(log+b.toString()).slice(-30000);
    const ready=/CREATOR_CONTROL_READY .*?"port":(\d+)/.exec(log), endpoint=/DevTools listening on ws:\/\/127\.0\.0\.1:(\d+)/.exec(log);
    if(ready)port=Number(ready[1]);if(endpoint)debug=Number(endpoint[1]);
  }
  child.stdout.on('data',output);child.stderr.on('data',output);
  const exited=new Promise(resolve=>{child.on('exit',resolve);child.on('error',e=>{log+=e.message;resolve();});});
  async function command(command,args={}) {
    return new Promise((resolve,reject)=>{
      const s=net.connect(port,'127.0.0.1',()=>s.write(JSON.stringify({id:crypto.randomUUID(),command,args,token})+'\n'));
      let reply='';s.setEncoding('utf8').setTimeout(180000,()=>s.destroy(Error('命令超时 '+command)));
      s.on('data',b=>reply+=b);s.on('error',reject);s.on('end',()=>{try{const r=JSON.parse(reply);if(!r.ok)throw Error(command+' '+r.error);resolve(r.result);}catch(e){reject(e);}});
    });
  }
  try {
    for(let i=0;i<300&&!port&&child.exitCode===null;i++)await wait(500);
    assert.ok(port,'工作台启动失败 '+log);
    let state;
    for(let i=0;i<100;i++) {
      try { state=await command('state.get'); } catch(e) { if(!e.message.includes('工作台正忙'))throw e;await wait(250);continue; }
      if(state.document.state.dialogues.some(d=>d.id==='line'))break;
      await wait(250);
    }
    assert.ok(state?.document.state.dialogues.some(d=>d.id==='line'),'启动工程没有载入 '+log);
    return await action(command,debug,state.document);
  } finally {
    if(port&&child.exitCode===null)await command('session.close',{discard:true}).catch(()=>{});
    if(child.exitCode===null)await Promise.race([exited,wait(15000)]);
    if(child.exitCode===null&&child.pid)execFileSync('taskkill',['/PID',String(child.pid),'/T','/F'],{windowsHide:true});
    await exited;
  }
}
async function playback(port,voice) {
  const tabs=await (await fetch('http://127.0.0.1:'+port+'/json/list')).json();
  const tab=tabs.find(t=>t.type==='page'&&t.url.startsWith('http://127.0.0.1'));
  assert.ok(tab);
  const ws=new WebSocket(tab.webSocketDebuggerUrl);
  try {
    await new Promise((ok,fail)=>{ws.onopen=ok;ws.onerror=fail;});
    const expression=`(async()=>{
      const played=[], original=HTMLMediaElement.prototype.play;
      HTMLMediaElement.prototype.play=function(){played.push(this);return original.call(this)};
      try {
        document.querySelector('#back-start').click();
        document.querySelector('#play').click();
        for(let i=0;i<100;i++){
          const a=played.find(a=>a.src.includes(${JSON.stringify(voice)})&&a.readyState>=2&&a.currentTime>.03);
          if(a)return {readyState:a.readyState,time:a.currentTime};
          await new Promise(r=>setTimeout(r,20));
        }
        throw Error('对白未播放 '+played.map(a=>[a.readyState,a.currentTime,a.error?.message]));
      }finally{HTMLMediaElement.prototype.play=original;}
    })()`;
    const result=await new Promise((ok,fail)=>{
      const timer=setTimeout(()=>fail(Error('浏览器播放检查超时')),12000);
      ws.onmessage=e=>{const r=JSON.parse(e.data);if(r.id===1){clearTimeout(timer);if(r.result?.exceptionDetails)fail(Error(r.result.exceptionDetails.exception?.description));else ok(r.result.result.value);}};
      ws.send(JSON.stringify({id:1,method:'Runtime.evaluate',params:{expression,awaitPromise:true,returnByValue:true,userGesture:true}}));
    });
    assert.ok(result.time>.03);return result;
  }finally{ws.close();}
}
async function verify(build,cache,game) {
  build=path.resolve(build);cache=path.resolve(cache);game=path.resolve(game);
  const fixture=await fs.mkdtemp(path.join(os.tmpdir(),'gss-portable-'));
  const A=path.join(fixture,'A'),B=path.join(fixture,'B'),data=path.join(B,'data');
  const ffmpeg=path.join(build,'runtime/tools/ffmpeg.exe'), cli=path.join(build,'apps/desktop/electron/gss-project.cjs');
  function tool(...args){return JSON.parse(execFileSync(process.execPath,[cli,...args],{windowsHide:true,encoding:'utf8'}));}
  try {
    await example(A,ffmpeg);
    await fs.mkdir(data,{recursive:true});
    const original=JSON.parse(await fs.readFile(path.join(A,'project.json'),'utf8'));
    const voice=original.state.dialogues[0].voice, ids=original.state.tracks.map(t=>t.id);
    const file=path.join(B,'开场 & 序章.gssproj'), edited=path.join(B,'工作台修改.gssproj');
    tool('pack',path.join(A,'project.json'),file,'--data',path.join(A,'data'));tool('validate',file);
    assert.equal(path.dirname(A),fixture);
    await fs.rm(A,{recursive:true});
    for(const [name,v] of Object.entries({'onboarding.json':{version:1,completed:true,engine:'none'},'asset-cache-config.json':{version:1,root:cache},'game-directory.json':{game}}))
      await fs.writeFile(path.join(data,name),JSON.stringify(v));
    const played=await session(build,data,file,async(cmd,debug,doc)=>{
      assert.deepEqual(doc.state.story,original.state.story);assert.deepEqual(doc.state.tracks.map(t=>t.id),ids);
      assert.equal(doc.state.assets.length,5);assert.equal(doc.state.dialogues[0].pendingVoice.assetId,original.state.dialogues[0].pendingVoice.assetId);
      assert.equal((await cmd('dialogue.lipSyncStatus',{clipId:'mouth'})).outdated,false);
      const seek=await cmd('preview.seek',{time:.25});assert.ok(seek.applied);assert.ok(seek.snapshot.actorInstances.some(a=>a.gaze?.length));
      const playing=await playback(debug,voice);
      await cmd('object.setTransform',{objectId:'cam',fov:41});await cmd('project.saveNew',{path:edited});
      // Launch the associated command while the original workbench owns the cache.
      execFileSync(path.join(build,'GSS.exe'),['--project',file],{windowsHide:true,timeout:20000,
        env:{...process.env,CREATOR_LIBRARY_DIR:data,CREATOR_CONTROL_HIDDEN:'1',CREATOR_TEST_INSTANCE:'1'}});
      for(let i=0;i<100;i++){
        const state=await cmd('state.get').catch(error=>{if(!error.message.includes('工作台正忙'))throw error;});
        if(state?.document.state.objects.find(o=>o.id==='cam').fov===original.state.objects.find(o=>o.id==='cam').fov)return playing;
        await wait(200);
      }
      throw Error('已打开的工作台没有接收文件关联启动请求');
    });
    const video=path.join(B,'short.mp4');
    await session(build,data,edited,async(cmd,debug,doc)=>{
      assert.equal(doc.state.objects.find(o=>o.id==='cam').fov,41);
      await cmd('video.export',{path:video,quality:'720',mode:'compatibility'});
    });
    const readback=path.join(B,'edit.json'),toolData=path.join(fixture,'skill');
    tool('unpack',edited,readback,'--data',toolData);
    const after=JSON.parse(await fs.readFile(readback,'utf8'));assert.deepEqual(after.extensions,original.extensions);
    assert.equal(after.state.objects.find(o=>o.id==='cam').fov,41);
    assert.deepEqual(after.state.tracks.find(t=>t.type==='expression').clips,original.state.tracks.find(t=>t.type==='expression').clips);
    const next=path.join(B,'下一版.gssproj');tool('pack',readback,next,'--data',toolData);tool('validate',next);
    const checked=path.join(B,'下一版.json');
    tool('unpack',next,checked,'--data',toolData);
    assert.deepEqual(JSON.parse(await fs.readFile(checked,'utf8')),after);
    const info=JSON.parse(execFileSync(path.join(build,'runtime/tools/ffprobe.exe'),['-v','error','-count_frames','-show_streams','-of','json',video]));
    assert.equal(+info.streams.find(s=>s.codec_type==='video').nb_read_frames,48);
    assert.ok(info.streams.some(s=>s.codec_type==='audio'));
    const decoded=execFileSync(ffmpeg,['-v','error','-i',video,'-t','1','-vn','-ac','1','-ar','16000','-f','s16le','pipe:1']);
    assert.ok(decoded.some((v,i)=>i%2===1&&v>2&&v<250),'对白区间应有声音');
    const frame=execFileSync(ffmpeg,['-v','error','-ss','0.25','-i',video,'-frames:v','1','-vf','scale=160:90','-pix_fmt','rgb24','-f','rawvideo','pipe:1']);
    let magenta=0;for(let i=0;i<frame.length;i+=3)if(frame[i]>175&&frame[i+1]<80&&frame[i+2]>175)magenta++;
    assert.ok(magenta>10,'画面应包含随包的品红场记图 '+magenta);
    return {frames:48,magentaPixels:magenta,playback:played,assets:after.state.assets.length,editedFov:41};
  } finally {
    assert.equal(path.dirname(fixture),os.tmpdir());assert.ok(path.basename(fixture).startsWith('gss-portable-'));
    await fs.rm(fixture,{recursive:true,force:true,maxRetries:3});
  }
}
if(require.main===module){
  if(process.argv.length!==5)throw Error('用法：node scripts/verify-portable-project.cjs <候选build> <当前受管理缓存的父目录> <游戏目录>');
  verify(...process.argv.slice(2)).then(r=>console.log(JSON.stringify(r)),e=>{console.error(e);process.exitCode=1;});
}

