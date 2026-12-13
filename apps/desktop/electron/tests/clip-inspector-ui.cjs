'use strict';
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const {pathToFileURL} = require('node:url');
const store = require('../project-store');

// Run the actual workbench with isolated media, catalogs and preview transport.
function fixtureServices() {
  window.q = selector => document.querySelector(selector);
  window.projectAPI = {onMenu(fn){window.fixtureMenu=fn;},edit(name){window.fixtureEdit=name;},onCloseRequest(){}};
  window.controlAPI = {
    onCommand(fn){ window.command = (name, args = {}) => fn(name, args); },
    load(){ return {name:'属性检查', document:structuredClone(window.fixtureDocument)}; }
  };
  const shared = [
    {id:'sound-a',type:'音乐',source:'a.wav',alias:'旧音乐',extension:'.wav'},
    {id:'sound-b',type:'音效',source:'b.wav',alias:'铃声',extension:'.wav'},
    {id:'picture',type:'贴图',source:'still.png',alias:'背景图',extension:'.png',visual:{kind:'image',width:16,height:9}},
    {id:'movie',type:'视频',source:'movie.mp4',alias:'视频素材',extension:'.mp4',visual:{kind:'video',width:16,height:9,fps:30,duration:10,hasAudio:true}}
  ].map(a=>({...a,scope:'shared'}));
  window.assetAPI = {
    listShared:async()=>shared,visualInfo:async a=>shared.find(x=>x.id===a.id).visual,
    preview:async()=>'',thumbnails:async()=>({'asset-actor-1':'test','scene-trainingroom':'test'})
  };
  window.Audio = class {
    duration = 4;
    load(){ if(this.onloadedmetadata)queueMicrotask(()=>this.onloadedmetadata?.()); }
    removeAttribute(){}
  };
  const faces = ['smile','frown','pending','unusable'].map((name,i)=>({
    name:'fixture_'+name+'_f',id:'asset-face-motion-fixture_'+name+'_f',length:2,
    channels:[{shape:i===3?'b_eye.eye_099':i===1?'b_brow.brow_001':'b_eye.eye_001',keys:[{time:0,value:100}]}]
  }));
  const transition = name=>({id:name,source:name,alias:'转场 '+name,renderer:'titan-ui-graph-v2',inDuration:.3,hold:.4,outDuration:.3});
  window.fetch = async (url,init) => {
    const endpoint=String(url).split('/').pop();
    if(endpoint==='sound-a.wav'&&window.fixtureLipWav)return new Response(Uint8Array.from(atob(window.fixtureLipWav),c=>c.charCodeAt(0)));
    let data=[];
    if(endpoint==='face-motions')data=faces.map(({channels,...row})=>row);
    else if(endpoint==='talk-curves')data=[{trigger:'b_mouth.mouth_002',weight:1,curves:[
      {shape:'b_mouth.mouth_002',keys:[[0,100,0,0],[.15,0,0,0],[.3,100,0,0]]},
      {shape:'b_mouth.mouth_003',keys:[[0,0,0,0],[.15,100,0,0],[.3,0,0,0]]}]}];
    else if(endpoint.startsWith('asset-face-motion-')){
      if(endpoint.includes('pending'))await new Promise(resolve=>window.finishFaceRead=resolve);
      data=faces.find(a=>a.id===endpoint);
    }else if(endpoint==='ui-transitions')data={entries:['wipe','fade'].map(transition)};
    else if(endpoint==='state'){
      window.lastPacket=JSON.parse(init.body);
      data={ok:true,id:window.lastPacket.id,sceneReady:true};
    }
    return new Response(JSON.stringify(data),{status:200});
  };
  window.setField=(selector,value)=>{
    const input=q(selector);
    if(input.type==='checkbox')input.checked=value;else input.value=value;
    input.dispatchEvent(new Event('change',{bubbles:true}));
  };
}

module.exports=async function(win,ui,temp) {
  async function js(code){
    const result=await win.webContents.executeJavaScript(`Promise.resolve().then(()=>eval(${JSON.stringify(code)})).then(value=>({value}),error=>({error:error.stack}))`);
    if(result.error)throw Error(code.slice(0,140)+'\n'+result.error);
    return result.value;
  }
  const filename=path.join(temp,'clip-inspector.html');
  const html=fs.readFileSync(path.join(ui,'index.html'),'utf8')
    .replace('<head>','<head><base href="'+pathToFileURL(ui+path.sep).href+'">')
    .replace('<script src="./classroom-props.js"></script>','')
    .replace('<script src="./app.js"></script>',()=>'<script>('+fixtureServices.toString()+')()</script><script src="./app.js"></script>');
  fs.writeFileSync(filename,html);
  await win.webContents.debugger.sendCommand('Emulation.setDeviceMetricsOverride',{width:1150,height:780,deviceScaleFactor:1,mobile:false});
  await win.loadFile(filename,{query:{performance:'1',idle:'1',faces:'1',animationLayers:'1',faceDecals:'1',arrangement:'1',
    faceNames:['b_eye.eye_001','b_eye.eye_099','b_brow.brow_001',...'001 002 003 004 008 010 012'.split(' ').map(n=>'b_mouth.mouth_'+n)].join(','),
    missingShapes:'ttmr:b_eye.eye_099',assets:'1',motions:'idle,shy',scenes:'classroom,trainingroom',uiTransitions:'2',
    composition:'1',postEffects:'1',screenMedia:'1',gizmoTrs:'1',codeUI:'1',physics:'1',physicsModes:'1'}});
  const fixture=await js(`(async()=>{
    await command('assets.list');
    const doc=(await command('state.get')).document,s=doc.state;
    s.current=1;s.selected=s.selectedClip=null;
    s.objects.push({id:'picture-layer',name:'画面层',type:'画面',icon:'image',parent:'scene',components:['media']});
    s.assets.push(...['smile','frown'].map((name,i)=>({id:'asset-face-motion-fixture_'+name+'_f',alias:i?'皱眉':'微笑',source:'fixture_'+name+'_f',type:'表情'})));
    const row=(type,id,target,payload,props={})=>({type,id:'track-'+id,target,name:id,...props,clips:[{id,name:'自定义 '+id,start:0,len:3,...payload}]});
    s.dialogues=[{id:'line',speaker:'手毬',text:'人工对白',voice:'sound-a',linked:true}];
    const lipSyncSource={audioClipId:'speech',signature:'initial'};
    s.tracks=[
      row('expression','face','ttmr',{assetId:s.assets.at(-2).id,sourceOffset:.25,fadeIn:.2,fadeOut:.4,playback:'hold',propertyKeys:{weight:[{time:0,value:65}]},storyTiming:{start:{unitId:'@story',edge:'start',offset:0},keys:'keep'}},{layerRole:'base'}),
      row('animation','motion','ttmr',{assetId:'asset-local-idle',layerPlayback:true},{layerRole:'base'}),
      row('scene','scene-cut','scene',{assetId:'scene-classroom'}),
      row('audio','sound','scene',{assetId:'sound-a',volume:.35,audioLoop:true,sourceOffset:.5,originalLoop:{start:2,end:6,frames:8,sampleRate:8000,sha256:'a'.repeat(64)},audioEffects:[CreatorPostEffects.audio('telephone','phone')]}),
      row('camera','camera','cam',{}),row('transform','trs','ttmr',{}),
      row('media','picture-clip','picture-layer',{assetId:'picture',start:10,mediaLayout:{opacity:.75},mediaKeys:{x:[{time:0,value:.1}]}}),
      row('dialogue','subtitle','ttmr',{dialogue:'line',start:5}),row('audio','speech','ttmr',{dialogue:'line',start:5}),
      row('expression','amplitude','ttmr',{assetId:'asset-local-mouth',start:5,lipMode:'amplitude',lipSyncSource,propertyKeys:{weight:[{time:0,value:10}]}}),
      row('expression','vowels','ttmr',{assetId:'asset-local-mouth',start:9,lipSyncSource,lipMode:'manual',lipVisemes:{a:'b_mouth.mouth_099',i:'b_mouth.mouth_004',u:'b_mouth.mouth_010',e:'b_mouth.mouth_012',o:'b_mouth.mouth_008'}}),
      row('ui','transition','scene',{uiKind:'transition',assetId:'wipe',start:10}),
      row('ui','code','scene',{uiKind:'code',codeUI:{...CreatorCodeUI.template},start:10}),
      row('visualFilter','filter','scene',{visualEffect:CreatorPostEffects.visual('memory'),start:10}),
      row('visualEffect','effect','scene',{visualEffect:CreatorPostEffects.visual('television'),start:10}),
      row('post','legacy-post','scene',{}, {enabled:false}),
      {id:'world',target:'scene',type:'world',name:'演出画面',clips:[]}
    ];
    return doc;
  })()`);
  const snapshot=()=>js("command('state.get').then(r=>r.document)");
  const load=async(doc,selected=doc.state.selectedClip)=>{
    doc=structuredClone(doc);doc.state.selected=null;doc.state.selectedClip=selected;
    await js('window.fixtureDocument='+JSON.stringify(doc)+";command('project.load',{path:'fixture',discard:true})");
  };
  const clip=(doc,id)=>doc.state.tracks.flatMap(t=>t.clips).find(c=>c.id===id);
  const click=selector=>js('q('+JSON.stringify(selector)+').click()');
  const set=(selector,value)=>js('setField('+JSON.stringify(selector)+','+JSON.stringify(value)+')');
  const apply=key=>js(`q('#${key}-picker-apply').onclick()`);
  const check=async(id,selectors)=>{
    await load(fixture,id);
    for(const selector of selectors)assert.ok(await js(`!!q(${JSON.stringify(selector)})`),id+' '+selector);
  };

  const compactTracks=await require('./compact-tracks-ui.cjs')({win,fixture,load,js,snapshot});
  await load(fixture,null);
  await js(`for(let b=q('[data-group-toggle][aria-expanded="false"]');b;b=q('[data-group-toggle][aria-expanded="false"]'))b.click();
    q('[data-track="track-face"]').scrollIntoView({block:'center'});new Promise(r=>requestAnimationFrame(()=>requestAnimationFrame(r)))`);
  const point=await js(`(()=>{const r=q('[data-clip="face"]').getBoundingClientRect();return {x:r.left+r.width/2,y:r.top+r.height*.6};})()`);
  for(const type of ['mousePressed','mouseReleased'])await win.webContents.debugger.sendCommand('Input.dispatchMouseEvent',{type,button:'left',clickCount:1,...point});
  assert.equal(await js("q('.clip-motion-name').textContent"),'微笑');
  assert.equal(await js("q('.clip-motion-original code').textContent"),'fixture_smile_f');
  assert.equal(await js("q('#clip-name').value"),'自定义 face');
  const before=await snapshot(), old=clip(before,'face');
  await click('#clip-expression-replace');
  await js("q('#expression-picker-search').value='fixture_frown';q('#expression-picker-search').oninput();q('[data-expression-pick]').click()");
  assert.ok(await js("q('#overlay').classList.contains('hidden') && !!q('.actor-source-picker')"));
  await js("new Promise((resolve,reject)=>{let n=0;const poll=()=>{if(lastPacket.actorInstances?.[0].faceShapes?.some(s=>s.name==='b_brow.brow_001'&&s.weight===1))return resolve();if(++n>150)return reject(Error('未收到候选表情'));setTimeout(poll,20);};poll();})");
  assert.equal((await snapshot()).state.current,before.state.current);
  await click('#expression-picker-cancel');
  assert.deepEqual(clip(await snapshot(),'face'),old);
  await click('#clip-expression-replace');
  await click('[data-expression-pick="asset-face-motion-fixture_frown_f"]');
  await apply('expression');
  const after=await snapshot();
  assert.deepEqual(clip(after,'face'),{...old,assetId:'asset-face-motion-fixture_frown_f',sourceOffset:0,weight:100});
  assert.equal(after.state.tracks.length,before.state.tracks.length);
  assert.equal(await js("window.lastPacket?.actorInstances[0]?.faceShapes?.find(x=>x.name==='b_brow.brow_001')?.weight"),.65,await js("q('#bridge-status').textContent"));
  await js("command('history.undo')");assert.equal(await js("q('.clip-motion-name').textContent"),'微笑');
  await js("command('history.redo')");assert.equal(await js("q('.clip-motion-name').textContent"),'皱眉');
  const saved=path.join(temp,'test-project.json');
  const previousLibrary=process.env.CREATOR_LIBRARY_DIR;
  try{
    process.env.CREATOR_LIBRARY_DIR=path.join(temp,'fixture-library');
    await store.writeNew(saved,after);
  }finally{
    if(previousLibrary===undefined)delete process.env.CREATOR_LIBRARY_DIR;else process.env.CREATOR_LIBRARY_DIR=previousLibrary;
  }
  await load((await store.read(saved)).doc);
  assert.equal(await js("q('.clip-motion-original code').textContent"),'fixture_frown_f');
  await set('#layer-playback','loop');await set('#clip-source-offset',.4);
  assert.equal(clip(await snapshot(),'face').playback,'loop');
  assert.equal(clip(await snapshot(),'face').sourceOffset,.4);

  // Generated labels follow the source. A manually edited label can also equal the old asset name.
  const beforeNaming=await snapshot(),named=structuredClone(fixture);
  clip(named,'face').name='微笑';
  await load(named,'face');
  await click('#clip-expression-replace');await click('[data-expression-pick="asset-face-motion-fixture_frown_f"]');await apply('expression');
  assert.equal(clip(await snapshot(),'face').name,'皱眉');
  await set('#clip-name','排练备注');await set('#clip-name','皱眉');
  await click('#clip-expression-replace');await click('[data-expression-pick="asset-face-motion-fixture_smile_f"]');await apply('expression');
  assert.equal(clip(await snapshot(),'face').name,'皱眉');
  await load(beforeNaming,'face');

  // No mutation after cancel, a late lock, a project switch, or failed channel preparation.
  const openPending=async()=>{
    await click('#clip-expression-replace');await click('[data-expression-pick="asset-face-motion-fixture_pending_f"]');
    await js("window.pendingApply=q('#expression-picker-apply').onclick();void 0");
  };
  await openPending();await click('#expression-picker-cancel');await js('finishFaceRead();pendingApply');
  assert.equal(clip(await snapshot(),'face').assetId,'asset-face-motion-fixture_frown_f');
  await click('#clip-expression-replace');await click('[data-expression-pick="asset-face-decal.Pale"]');
  await click('[data-track-lock="track-face"]');await apply('expression');
  assert.match(await js("q('#expression-picker-error').textContent"),/锁定/);
  await click('#expression-picker-cancel');assert.equal(await js("q('#clip-expression-replace').disabled"),true);
  await click('[data-track-lock="track-face"]');await click('#clip-expression-replace');
  await click('[data-expression-pick="asset-face-motion-fixture_unusable_f"]');await apply('expression');
  assert.ok(await js("q('#expression-picker-error').textContent.length"));
  await click('[data-expression-pick="asset-face-decal.Pale"]');await load(fixture,'face');
  assert.equal(await js("q('.actor-source-picker')===null"),true);
  assert.equal(clip(await snapshot(),'face').assetId,clip(fixture,'face').assetId);
  const missing=structuredClone(fixture);clip(missing,'face').assetId='missing-face';
  await load(missing,'face');assert.match(await js("q('.clip-motion-source').textContent"),/missing-face/);
  await click('#clip-expression-replace');await set('#expression-picker-kind','effect');await click('[data-expression-pick="asset-face-decal.Pale"]');await apply('expression');
  assert.equal(clip(await snapshot(),'face').assetId,'asset-face-decal.Pale');
  await check('vowels',['[data-viseme-map="a"]','[data-viseme-slider="a"]','[data-inspect-related="speech"]']);
  assert.equal(await js(`q('[data-viseme-map="a"]').value`),'b_mouth.mouth_099');
  await set('[data-viseme-map="a"]','b_mouth.mouth_003');assert.equal(clip(await snapshot(),'vowels').lipVisemes.a,'b_mouth.mouth_003');
  await click('[data-inspect-related="speech"]');assert.ok(await js("!!q('#lip-mode')"));
  await check('amplitude',['#clip-expression-replace','#expression-key']);
  await click('#clip-expression-replace');assert.equal(await js("!!q('[data-expression-pick=\"asset-face-decal.Pale\"]')"),false);
  await click('[data-expression-pick="asset-face-b_mouth.mouth_002"]');await apply('expression');
  assert.equal(clip(await snapshot(),'amplitude').lipEdited,true);

  await check('scene-cut',['#clip-scene-replace']);
  await click('#clip-scene-replace');await click('[data-scene-pick="scene-trainingroom"]');await apply('scene');
  assert.equal(await js('lastPacket.sceneId'),'trainingroom');
  await check('sound',['#clip-audio-replace','#clip-audio-rate','#clip-original-loop','[data-afx-param]']);
  await click('#clip-audio-replace');await click('[data-audio-pick="sound-b"]');await apply('audio');
  await set('#clip-audio-rate',1.5);
  const sound=clip(await snapshot(),'sound');
  assert.equal(sound.assetId,'sound-b');assert.equal(sound.originalLoop,undefined);assert.equal(sound.sourceOffset,0);
  assert.equal(sound.volume,.35);assert.equal(sound.mediaRate,1.5);assert.equal(sound.audioEffects[0].id,'phone');

  await check('picture-clip',['[data-media-replace]','[data-media-field="opacity"]','[data-composition-layout="width"]']);
  await click('[data-media-replace]');await click('[data-media-pick="movie"]');await apply('media');
  const media=await snapshot(),picture=clip(media,'picture-clip'),soundtrack=media.state.tracks.find(t=>t.type==='audio'&&t.clips.some(c=>c.mediaLink===picture.mediaLink)).clips[0];
  assert.equal(picture.assetId,'movie');assert.equal(picture.name,'自定义 picture-clip');
  assert.deepEqual(picture.mediaKeys,clip(fixture,'picture-clip').mediaKeys);assert.equal(soundtrack.assetId,'movie');
  await set('[data-media-rate]',1.25);await load(await snapshot(),soundtrack.id);
  assert.equal(await js("!q('#clip-audio-rate').disabled && q('#clip-audio-offset').disabled"),true);
  assert.equal(clip((await snapshot()),soundtrack.id).len,2.4);
  await click('[data-inspect-related="picture-clip"]');assert.equal(await js("q('[data-media-rate]').value"),'1.25');
  await check('camera',['[data-camera-field="fov"]','#visibility-key']);await click('#visibility-key');await set('#object-visible',false);
  assert.equal(clip(await snapshot(),'camera').propertyKeys.visible[0].value,false);
  await check('trs',['[data-camera-field="position"]','[data-camera-field="rotation"]','[data-camera-field="scale"]','#object-visible']);
  await check('motion',['#clip-motion-replace','#clip-source-offset','#layer-end','#layer-loop']);
  const overlay=structuredClone(fixture),body=overlay.state.tracks.find(t=>t.type==='animation');
  body.layerRole='overlay';await load(overlay,'motion');
  for(const selector of ['#layer-blend','#layer-scope','#layer-weight'])assert.ok(await js(`!!q('${selector}')`));
  await check('subtitle',['#dialogue-speaker-edit','#dialogue-ui-style','#dialogue-edit','[data-dialogue-layout="x"]']);
  await set('#subtitle-font','wenkai');
  assert.equal((await snapshot()).state.dialogues[0].subtitleFont,'wenkai');
  await js("command('history.undo')");assert.equal((await snapshot()).state.dialogues[0].subtitleFont,undefined);
  const batch=structuredClone(fixture),subs=batch.state.tracks.find(t=>t.type==='dialogue');
  Object.assign(subs.clips[0],{groupId:'visuals',dialogueLayout:{x:.08}});
  subs.clips.push({...subs.clips[0],id:'subtitle-2',start:12,dialogueLayout:{scale:1.6,y:.15}});
  batch.state.clipGroups=[{id:'visuals',name:'画面组'}];
  const image=clip(batch,'picture-clip');
  Object.assign(image,{groupId:'visuals',compositionLayout:{height:.4,flipX:true,cropRight:.45}});
  const locked={...subs,id:'locked-subs',locked:true,clips:[{...subs.clips[0],id:'locked-sub',start:16}]};
  batch.state.tracks.push(locked);
  batch.state.current=5.5;
  await load(batch,null);
  await click('#select-all-dialogue');
  assert.equal(await js("q('#batch-type').options.length"),1);
  assert.equal(await js("q('[data-dialogue-layout=scale]').placeholder"),'多种值');
  await set('[data-dialogue-layout=scale]','130');
  const scaled=await snapshot();
  assert.deepEqual(clip(scaled,'subtitle').dialogueLayout,{x:.08,scale:1.3});
  assert.deepEqual(clip(scaled,'subtitle-2').dialogueLayout,{scale:1.3,y:.15});
  assert.deepEqual(clip(scaled,'locked-sub').dialogueLayout,{x:.08});
  assert.deepEqual(clip(scaled,'picture-clip'),image);
  await js("new Promise((resolve,reject)=>{let n=0;const poll=()=>{if(window.lastPacket?.composition?.nodes.some(x=>x.id==='subtitle'&&x.scale===1.3))return resolve();if(++n>150)return reject(Error('未收到字幕缩放预览'));setTimeout(poll,20);};poll();})");
  await js("command('history.undo')");
  assert.deepEqual(clip(await snapshot(),'subtitle').dialogueLayout,{x:.08});
  assert.deepEqual(clip(await snapshot(),'subtitle-2').dialogueLayout,{scale:1.6,y:.15});
  await js("command('history.redo')");
  await load(await snapshot(),'picture-clip');
  assert.ok(await js("q('[data-picture-flag=flipX]').indeterminate"));
  await set('[data-composition-layout=width]','150');
  const resized=await snapshot();
  assert.equal(clip(resized,'subtitle').compositionLayout.height,1.5);
  assert.equal(clip(resized,'subtitle-2').compositionLayout.width,1.5);
  assert.ok(Math.abs(clip(resized,'picture-clip').compositionLayout.height-.6)<1e-8);
  assert.equal(clip(resized,'locked-sub').compositionLayout,undefined);
  assert.deepEqual(clip(resized,'picture-clip').mediaKeys,image.mediaKeys);
  await set('[data-composition-layout=cropLeft]','65');
  assert.deepEqual((await snapshot()).state.tracks,resized.state.tracks);
  await set('[data-composition-layout=opacity]','50');
  const faded=await snapshot();
  assert.equal(clip(faded,'subtitle').compositionLayout.opacity,.5);
  assert.equal(clip(faded,'picture-clip').compositionLayout.opacity,.5);
  store.validate(faded);
  const fonts=structuredClone(batch);
  fonts.state.tracks=fonts.state.tracks.filter(t=>t.id!=='locked-subs');
  fonts.state.dialogues.push({...fonts.state.dialogues[0],id:'second-line',subtitleFont:'noto-serif'});
  clip(fonts,'subtitle-2').dialogue='second-line';
  await load(fonts,null);await click('#select-all-dialogue');
  assert.equal(await js("q('#batch-subtitle-font').value"),'');
  await set('#batch-subtitle-font','noto-sans');
  const fontDoc=await snapshot();
  assert.ok(fontDoc.state.dialogues.every(d=>d.subtitleFont==='noto-sans'));
  store.validate(fontDoc);
  await js("command('history.undo')");
  assert.deepEqual((await snapshot()).state.dialogues.map(d=>d.subtitleFont||'default'),['default','noto-serif']);
  const mediaBatch=structuredClone(fixture),mediaTrack=mediaBatch.state.tracks.find(t=>t.type==='media');
  mediaBatch.state.clipGroups=[{id:'pictures',name:'画面'}];
  mediaTrack.clips[0].groupId='pictures';
  mediaTrack.clips.push({...mediaTrack.clips[0],id:'other-picture',start:16,mediaLayout:{opacity:.4},mediaKeys:{}});
  await load(mediaBatch,'picture-clip');
  assert.equal(await js("q('[data-batch-media=opacity]').placeholder"),'多种值');
  await set('[data-batch-media=x]','25');
  const moved=await snapshot();
  assert.deepEqual(clip(moved,'picture-clip').mediaKeys.x,[{time:0,value:.25}]);
  assert.equal(clip(moved,'other-picture').mediaLayout.x,.25);
  assert.equal(clip(moved,'other-picture').mediaLayout.opacity,.4);
  await js("command('history.undo')");
  assert.deepEqual(clip(await snapshot(),'picture-clip').mediaKeys.x,[{time:0,value:.1}]);
  await check('transition',['#ui-effect-choice','[data-composition-layout="opacity"]']);
  await set('#ui-effect-choice','fade');assert.equal(clip(await snapshot(),'transition').assetId,'fade');
  await check('code',['[data-ui-code="html"]','[data-ui-code="css"]','[data-ui-code="js"]','#clip-source-offset']);
  await check('filter',['[data-fx-preset]','[data-fx-scope]','[data-fx-param="tone"]']);
  await check('effect',['[data-fx-enable]','[data-fx-param="rollSpeed"]','[data-fx-fade="fadeIn"]']);
  await check('legacy-post',['#clip-render-settings']);
  await click('[data-track-menu="world"]');assert.ok(await js(`!!q('#modal [data-composition-layout="width"]')`));await click('#modal [data-close]');
  const seam=structuredClone(fixture),pictureTrack=seam.state.tracks.find(t=>t.type==='media');
  pictureTrack.clips.push({...pictureTrack.clips[0],id:'next-picture',start:13});
  seam.state.transitions=[{id:'join',trackId:pictureTrack.id,leftId:'picture-clip',rightId:'next-picture',kind:'dissolve',duration:.5}];
  await load(seam,'picture-clip');await click('[data-clip-seam="join"]');
  assert.equal(await js("q('#seam-duration').value"),'0.5');await click('#modal [data-close]');
  const grouped=structuredClone(fixture);
  grouped.state.clipGroups=[{id:'pair',name:'演出'}];
  for(const id of ['face','motion'])clip(grouped,id).groupId='pair';
  await load(grouped,'face');await set('#batch-type','expression');await set('#batch-member','face');
  assert.equal(await js("q('.clip-motion-name').textContent"),'微笑');
  await load(fixture,'motion');
  const addGaze=async kind=>{
    await click('[data-track-menu="track-motion"]');
    await click('[data-track-gaze="'+kind+'"]');
    return (await snapshot()).state.selectedClip;
  };
  const lookId=await addGaze('look');
  await set('[data-gaze="target"]','point');await set('[data-gaze="point0"]','3.5');
  await set('[data-gaze="preset"]','eyes');await click('#expression-key');
  const awayId=await addGaze('away');
  await click('#gaze-roll');await set('[data-gaze="style"]','sky');
  const savedGaze=await snapshot();store.validate(savedGaze);
  assert.equal(clip(savedGaze,lookId).gaze.point[0],3.5);
  assert.equal(clip(savedGaze,lookId).gaze.head,0);
  assert.equal(clip(savedGaze,lookId).propertyKeys.weight.length,1);
  assert.equal(clip(savedGaze,awayId).name,'移开目光 · 抬眼望天');
  assert.ok(savedGaze.state.tracks.findIndex(t=>t.clips.some(c=>c.id===awayId))<savedGaze.state.tracks.findIndex(t=>t.clips.some(c=>c.id===lookId)));
  await load(savedGaze,awayId);assert.equal(await js("q('[data-gaze=style]').value"),'sky');
  // Exercise the same UI, decoder, project serialization and state packet used by the workbench.
  const sentenceDoc=structuredClone(fixture);
  sentenceDoc.state.tracks=sentenceDoc.state.tracks.filter(t=>!t.clips.some(c=>c.lipSyncSource));
  sentenceDoc.state.tracks.push({type:'expression',target:'ttmr',id:'smile-mouth',name:'嘴角',clips:[
    {id:'smile-mouth-clip',assetId:'asset-face-b_mouth.mouth_002',name:'微笑嘴角',start:5,len:3,weight:100}]});
  sentenceDoc.state.current=6;
  const wav=Buffer.alloc(44+16000*2);wav.write('RIFF');wav.writeUInt32LE(wav.length-8,4);wav.write('WAVEfmt ',8);
  wav.writeUInt32LE(16,16);wav.writeUInt16LE(1,20);wav.writeUInt16LE(1,22);wav.writeUInt32LE(8000,24);
  wav.writeUInt32LE(16000,28);wav.writeUInt16LE(2,32);wav.writeUInt16LE(16,34);wav.write('data',36);wav.writeUInt32LE(wav.length-44,40);
  for(let i=1600;i<14400;i++)if(i<5200||i>8800)wav.writeInt16LE(Math.round(8000*Math.sin(i*.2)),44+2*i);
  await js('window.fixtureLipWav='+JSON.stringify(wav.toString('base64')));
  await load(sentenceDoc,'speech');assert.equal(await js("q('#lip-mode').value"),'emotion');
  await js("q('#generate-lipsync').onclick()");
  const sentence=await snapshot();store.validate(sentence);
  const generated=sentence.state.tracks.flatMap(t=>t.clips).find(c=>c.lipSyncSource);
  assert.equal(generated.lipMode,'emotion');assert.ok(!generated.lipVisemes);
  assert.equal(generated.lipCycleOffset,0);
  await load(sentence,generated.id);
  async function mouthAt(time){
    await js("command('preview.seek',{time:"+time+"})");
    return js("Object.fromEntries(lastPacket.actorInstances[0].faceShapes.map(s=>[s.name,s.weight]))");
  }
  const open=await mouthAt(5.45),closed=await mouthAt(5.3),pause=await mouthAt(6);
  assert.ok(open['b_mouth.mouth_003']>.65&&open['b_mouth.mouth_002']<.35);
  assert.ok((closed['b_mouth.mouth_003']||0)<.01);
  assert.equal(pause['b_mouth.mouth_002'],1);
  assert.equal(pause['b_mouth.mouth_003']||0,0);
  const editorFocus=await require('./editor-focus-ui.cjs')({win,fixture,load,js,snapshot});
  const timelineMediaDrop=await require('./timeline-media-drop-ui.cjs')({win,fixture,load,js,snapshot});
  const timelineViewport=await require('./timeline-viewport-ui.cjs')({win,fixture,load,js,snapshot});
  return {clipInspector:'passed',compactTracks,editorFocus,timelineMediaDrop,timelineViewport};
};
