// Create an editable two-second example and its authoring library in a NEW directory.
'use strict';
const fs = require('node:fs/promises');
const path = require('node:path');
const crypto = require('node:crypto');
const {execFileSync} = require('node:child_process');
const gaze = require('../../apps/desktop/ui/gaze');
const composition = require('../../apps/desktop/ui/composition');
async function example(dir,ffmpeg) {
  await fs.mkdir(dir); // refuse existing destinations
  const data=path.join(dir,'data'), projectId=crypto.randomUUID(), area=path.join(data,'projects',projectId);
  await fs.mkdir(area,{recursive:true});
  await fs.mkdir(path.join(data,'shared'));
  const assets=[];
  async function asset(type,filename,filter,shared=false) {
    const id=crypto.randomUUID(), extension=path.extname(filename);
    const a={id,type,alias:'',source:filename,extension,scope:shared?'shared':'project'};
    const base=shared?path.join(data,'shared'):area;
    const args=extension==='.png'?['-frames:v','1']:['-ac','1','-ar','24000'];
    execFileSync(ffmpeg,['-nostdin','-v','error','-f','lavfi','-i',filter,...args,path.join(base,id+extension)],{windowsHide:true});
    if(extension==='.png')a.visual={kind:'image',width:96,height:64};
    if(shared)await fs.writeFile(path.join(base,id+'.json'),JSON.stringify(a));
    else { a.projectId=projectId; assets.push(a); }
    return a;
  }
  const image=await asset('贴图','场记.png','color=magenta:size=96x64');
  await asset('贴图','场记.png','color=green:size=96x64'); // same name, off timeline
  const voice=await asset('音效','生成对白.wav','flite=text=Hello:voice=slt');
  voice.voiceTiming={frameRate:30,frameCount:24,phonemes:[{phoneme:'e',startFrame:4,endFrame:8}]};
  const pending={...voice,id:crypto.randomUUID(),alias:'待应用对白'};
  assets.push(pending);
  await fs.copyFile(path.join(area,voice.id+'.wav'),path.join(area,pending.id+'.wav'));
  const shared=await asset('音效','提示音.wav','sine=frequency=880:duration=0.2',true);
  const state={version:1,projectId,sceneId:'trainingroom',current:0,selected:'cam',selectedClip:null,fov:35,
    globalSettings:{outlineEnabled:true,outlineWidth:.15,physicsEnabled:false,duration:2,fps:24,aspect:'16:9'},
    objects:[
      {id:'scene',type:'场景',parent:null,components:[],icon:'box',name:'场景'},
      {id:'ttmr',type:'角色',parent:'scene',components:['animation','expression'],icon:'user',name:'月村手毬',transform:{position:[0,0,0],rotation:[0,0,0]}},
      {id:'cam',type:'相机',parent:'scene',components:['camera'],icon:'camera',name:'相机',transform:{position:[0,1.3,2.4],rotation:[0,180,0]},fov:35},
      {id:'picture',type:'画面',parent:'scene',components:['media'],icon:'image',name:'场记',mediaLayout:{width:.22,height:.22}}
    ],assets,dialogues:[{id:'line',speaker:'P',text:'你好',voice:voice.id,linked:true,
      translation:{sourceText:'你好',sourceSpeaker:'P',text:'こんにちは'},pendingVoice:{assetId:pending.id,reason:'试听'},
      cookedFor:{text:'你好',language:'all_ja',reference:{id:'fixture'}}}],
    story:{version:1,units:[{id:'unit',kind:'dialogue',name:'开场',placement:'flow',at:0,gap:0,before:0,after:0,contentLength:1,dialogueId:'line'}],tail:1},tracks:[]};
  function track(type,target,c,extra={}) {
    state.tracks.push({id:'track-'+c.id,type,name:c.name,target,clips:[{start:0,len:1,...c}],...extra});
  }
  track('camera','cam',{id:'shot',name:'镜头',len:2});
  track('dialogue','ttmr',{id:'caption',name:'字幕',dialogue:'line'});
  track('audio','ttmr',{id:'speech',name:'对白',dialogue:'line'});
  track('audio','scene',{id:'chime',name:'提示',assetId:shared.id,start:1.4,len:.2});
  track('media','picture',{id:'slate',name:'场记',assetId:image.id,len:2});
  track('expression','ttmr',{id:'mouth',name:'口型',assetId:'asset-local-mouth',lipMode:'amplitude',weight:60,
    propertyKeys:{weight:[{time:0,value:0},{time:.25,value:90},{time:.75,value:0}]},
    lipSyncSource:{audioClipId:'speech',signature:JSON.stringify([projectId,24,'ttmr',0,1,0,1,0,0,'line',voice.id])}});
  track('animation','ttmr',{id:'look',name:'看向相机',gaze:gaze.create('look',[0,1,2],17),storyTiming:{start:{unitId:'unit',edge:'start',offset:0},keys:'keep'}},{layerRole:'overlay'});
  composition.initialize(state,crypto.randomUUID);
  const doc={format:'gakumas-creator-project',version:1,resources:{character:'ttmr-casl-0002-prepared'},state,extensions:{example:{revision:7}}};
  await fs.writeFile(path.join(dir,'project.json'),JSON.stringify(doc,null,2));
}
if(require.main===module) example(path.resolve(process.argv[2]),process.argv[3]||'ffmpeg').catch(e=>{console.error(e.message);process.exitCode=1;});
module.exports={example};

