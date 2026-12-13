'use strict';
const test=require('node:test'), assert=require('node:assert/strict');
const fs=require('node:fs/promises'), os=require('node:os'), path=require('node:path'), crypto=require('node:crypto');
const cli=require('../gss-project.cjs').run, store=require('../project-files'), startup=require('../startup-project');
const sha=b=>crypto.createHash('sha256').update(b).digest();
async function fixture(t) {
  const root=await fs.mkdtemp(path.join(os.tmpdir(),'gss-format-'));
  t.after(async()=>{assert.equal(path.dirname(root),os.tmpdir());await fs.rm(root,{recursive:true,force:true});});
  const A=path.join(root,'A'),B=path.join(root,'B'),file=path.join(root,'作品.gssproj'),projectId=crypto.randomUUID();
  const a={id:crypto.randomUUID(),type:'音效',source:'对白.wav',alias:'',scope:'project',extension:'.wav',projectId};
  const doc={format:'gakumas-creator-project',version:1,resources:{character:'ttmr-casl-0002-prepared'},extensions:{director:{revision:3}},
    state:{version:1,projectId,selected:null,selectedClip:null,current:0,fov:35,objects:[{id:'scene',name:'场景',type:'场景',icon:'box',parent:null,components:[]}],
    tracks:[{id:'t',name:'可选扩展',type:'custom-track',target:'scene',clips:[{id:'clip',name:'测试',assetId:a.id,start:0,len:1,custom:{amount:3}}]}],assets:[a],dialogues:[]}};
  const dir=path.join(A,'projects',projectId);
  await fs.mkdir(dir,{recursive:true});
  const bytes=Buffer.from('artificial byte fixture');
  await fs.writeFile(path.join(dir,a.id+'.wav'),bytes);
  const json=path.join(root,'旧.json');await fs.writeFile(json,JSON.stringify(doc));
  return {root,A,B,file,json,doc,a,bytes,dir};
}
function encode(original,change) {
  const header=Buffer.from(original.subarray(0,48)),length=header.readUInt32LE(12);
  const m=JSON.parse(original.subarray(48,48+length)),start=48+length;
  const doc=JSON.parse(original.subarray(start,start+m.document.size)),blobs=original.subarray(start+m.document.size);
  change(doc,m);
  const bytes=Buffer.from(JSON.stringify(doc));
  m.document={size:bytes.length,sha256:sha(bytes).toString('hex')};
  const manifest=Buffer.from(JSON.stringify(m));sha(manifest).copy(header,16);header.writeUInt32LE(manifest.length,12);
  return Buffer.concat([header,manifest,bytes,blobs]);
}
test('仅用作基础场景的共享图片随包迁移，换景继续引用同一素材',async t=>{
  const {A,B,file,doc}=await fixture(t);
  const picture={id:crypto.randomUUID(),scope:'shared',type:'贴图',alias:'',source:'场景.png',extension:'.png'};
  const bytes=Buffer.from('scene image fixture'),shared=path.join(A,'shared');
  await fs.mkdir(shared);
  await fs.writeFile(path.join(shared,picture.id+'.png'),bytes);
  await fs.writeFile(path.join(shared,picture.id+'.json'),JSON.stringify(picture));
  doc.state.sceneId='2d-image-'+picture.id;
  await store.create({dataRoot:A}).writeNew(file,doc);
  const loaded=(await store.create({dataRoot:B}).read(file)).doc.state;
  const asset=loaded.assets.find(a=>a.id===picture.id);
  assert.equal(asset.scope,'project');
  assert.deepEqual(await fs.readFile(path.join(B,'projects',loaded.projectId,asset.id+'.png')),bytes);
  const removal=require('../../ui/project-removal'),lookup=id=>loaded.assets.find(a=>a.id===id);
  assert.equal(removal.sceneAt(loaded,0,2,lookup),doc.state.sceneId);
  loaded.tracks.push({id:'s',target:'scene',type:'scene',clips:[{assetId:asset.id,id:'bg',start:1,len:1}]});
  assert.equal(removal.sceneAt(loaded,0,2,lookup),'');
  assert.equal(removal.sceneAt(loaded,2,2,lookup),doc.state.sceneId);
  removal.asset(loaded,asset,lookup);
  assert.equal(loaded.sceneId,null);
  assert.ok(!loaded.tracks.some(t=>t.clips.some(c=>c.id==='bg')));
});
test('旧 JSON 迁移，缺失依赖按 ID 和片段报告，重新定位，B 读回另存',async t=>{
  const {root,A,B,file,json,doc,a,dir,bytes}=await fixture(t);
  const original=await fs.readFile(json),source=path.join(dir,a.id+'.wav'),replacement=path.join(root,'恢复.wav');
  await fs.rename(source,replacement);
  await assert.rejects(cli(['pack',json,file,'--data',A]),e=>e.message.includes(a.id)&&e.message.includes('片段 clip'));
  const map=path.join(root,'媒体.json');await fs.writeFile(map,JSON.stringify({[a.id]:'恢复.wav'}));
  await cli(['pack',json,file,'--data',A,'--media',map]);assert.deepEqual(await fs.readFile(json),original);
  assert.equal(startup.projectFile(['--project',file]),file);
  await cli(['validate',file]);await fs.unlink(replacement);
  const unpacked=path.join(root,'技能读回.json');await cli(['unpack',file,unpacked,'--data',B]);
  assert.deepEqual(await fs.readFile(path.join(B,'projects',a.projectId,a.id+'.wav')),bytes);
  const next=JSON.parse(await fs.readFile(unpacked));assert.deepEqual(next.state,doc.state);
  next.state.tracks[0].name='工作台修订';await fs.writeFile(unpacked,JSON.stringify(next));
  const file2=file+'.gssproj';await cli(['pack',unpacked,file2,'--data',B]);
  const files=store.create({dataRoot:B});const result=await files.read(file2);
  assert.deepEqual(result.doc,next);await assert.rejects(files.writeNew(file2,next),/EEXIST/);
  await fs.appendFile(file2,'changed');await assert.rejects(files.write(file2,next,result.hash),/外部修改/);
  assert.equal((await fs.readFile(file2)).subarray(-7).toString(),'changed');
});
test('逐版升级、未知必需功能、路径边界、媒体校验和中断均保护原件',async t=>{
  const {A,B,file,json}=await fixture(t);await cli(['pack',json,file,'--data',A]);
  const original=await fs.readFile(file),files=store.create({dataRoot:B});
  const old=encode(original,d=>{d.version=1;delete d.requiredFeatures;});
  await fs.writeFile(file,old);const {doc}=await files.read(file,{install:false});
  assert.deepEqual(doc.requiredFeatures,[]);assert.deepEqual(doc.extensions,{director:{revision:3}});
  const future=Buffer.from(original);future.writeUInt32LE(100,8);
  const corrupt=Buffer.from(original);corrupt[corrupt.length-1]^=1;
  for(const bytes of [future,corrupt,original.subarray(0,-1),encode(original,d=>d.version++),
    encode(original,d=>d.requiredFeatures=['new-codec']),encode(original,(d,m)=>m.assets[0].id='../bad'),
    encode(original,(d,m)=>m.assets[0].size=2**40),encode(original,d=>d.state.assets[0].extension='/../bad')]) {
    await fs.writeFile(file,bytes);await assert.rejects(files.read(file));assert.deepEqual(await fs.readFile(file),bytes);
  }
  await assert.rejects(fs.stat(path.join(B,'projects',doc.state.projectId)),{code:'ENOENT'});
  await fs.writeFile(file,original);const hash=sha(original).toString('hex');
  await assert.rejects(files.write(file,doc,hash),/缺少工程素材/);assert.deepEqual(await fs.readFile(file),original);
});
test('同项目同 ID 冲突分配独立目录，素材 ID 和旧内容保留',async t=>{
  const {A,B,file,json,doc,a,bytes}=await fixture(t);await cli(['pack',json,file,'--data',A]);
  const old=path.join(B,'projects',a.projectId);await fs.mkdir(old,{recursive:true});const prior=path.join(old,a.id+'.wav');
  await fs.writeFile(prior,'another work');const result=await store.create({dataRoot:B}).read(file);
  assert.notEqual(result.doc.state.projectId,doc.state.projectId);const copy=result.doc.state.assets[0];
  assert.equal(copy.id,a.id);assert.deepEqual(await fs.readFile(path.join(B,'projects',copy.projectId,a.id+'.wav')),bytes);
  assert.equal(await fs.readFile(prior,'utf8'),'another work');
});
test('游戏音频按当前批次 ID 恢复，保留循环点，校验不同版本的源文件',async t=>{
  const {A,B,file,doc,a,dir,bytes}=await fixture(t);const id='bank:'+'a'.repeat(64);
  a.filmAudio={name:'cue',source:'ACB',catalogId:id,originalLoop:{start:3,end:90,frames:100,sampleRate:24000,sha256:sha(bytes).toString('hex')}};
  await store.create({dataRoot:A}).writeNew(file,doc);
  assert.ok(!(await fs.readFile(file)).includes(bytes));const source=path.join(dir,a.id+'.wav');
  const receiver=store.create({dataRoot:B,resolveFilm:async ids=>{assert.deepEqual(ids,[id]);return [{catalogId:id,file:source}];}});
  const result=await receiver.read(file);assert.deepEqual(result.doc.state.assets[0].filmAudio.originalLoop,a.filmAudio.originalLoop);
  await fs.writeFile(source,'wrong');await assert.rejects(receiver.read(file),/内容不符/);
});

