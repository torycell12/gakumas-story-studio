'use strict';
// Run main-process orchestration with fake Electron and fake child processes.
const test=require('node:test'),assert=require('node:assert/strict'),fs=require('node:fs'),path=require('node:path'),vm=require('node:vm');
const {EventEmitter}=require('node:events'),{PassThrough}=require('node:stream');
async function start(mode,{hidden=false}={}){
 const handlers=new Map(),windows=[],spawns=[],events=[];let finished,relaunches=0;
 const service=new Proxy({}, {get:()=>async()=>{}});
 const catalog=path.resolve('fixture/cache/runs/id/catalog'),visual={catalog,view:path.join(catalog,'player-view')};
 const cache={initialise:async()=>{},pinVisual:async()=>{if(mode==='invalid')throw Error('清单已变化');return mode==='missing'?null:visual;},info:async()=>({warning:'请准备资源',visualNext:mode!=='missing'}),rejectVisual:()=>{},isBusy:()=>false,close:async()=>{}};
 class Window extends EventEmitter{
  constructor(options){super();this.options=options;this.kind=options.frame===false?'splash':'destination';windows.push(this);this.webContents=new EventEmitter();this.webContents.mainFrame={url:''};this.webContents.setWindowOpenHandler=()=>{};this.webContents.send=()=>{};}
  setMenu(menu){this.menu=menu;}setMenuBarVisibility(){}isDestroyed(){return Boolean(this.destroyed);}getNativeWindowHandle(){return Buffer.alloc(8);}
  setOpacity(value){this.opacity=value;}getOpacity(){return this.opacity??1;}
  setIgnoreMouseEvents(value){this.ignoreMouse=value;}
  setFocusable(value){this.options.focusable=value;}setSkipTaskbar(value){this.options.skipTaskbar=value;}
  showInactive(){
   assert.equal(this.getOpacity(),0);assert.equal(this.ignoreMouse,true);
   assert.equal(this.options.focusable,false);assert.equal(this.options.skipTaskbar,true);
   events.push('map transparent parent');
  }
  show(){events.push('show '+this.kind);}
  hide(){events.push('hide '+this.kind);}
  destroy(){this.destroyed=true;events.push('destroy '+this.kind);}
  async loadFile(file){
   assert.equal(path.basename(file),'startup.html');this.emit('ready-to-show');
   if(mode==='cancel')this.emit('close',{preventDefault(){}});
  }
  async loadURL(url){this.loaded=url;this.webContents.mainFrame.url=url;this.webContents.emit('did-finish-load');events.push('page loaded');}
 }
 const app={getPath:()=>path.resolve('fixture/profile'),setPath(){},requestSingleInstanceLock:()=>true,on(){},quit(){events.push('quit');},relaunch(){relaunches++;},whenReady:()=>({then(fn){finished=Promise.resolve().then(fn);return finished;}})};
 const electron={app,BrowserWindow:Window,Menu:{buildFromTemplate:x=>x},ipcMain:{handle:(n,f)=>handlers.set(n,f),on(){}},dialog:{showErrorBox:(title,message)=>{throw Error(title+': '+message);}},safeStorage:{}};
 const fakeRequire=name=>{
  if(name==='electron')return electron;
  if(name==='./runtime-paths')return {...require('../runtime-paths'),data:()=>path.resolve('fixture/user-data'),configure(){}};
  if(name==='./window-layout')return {options:()=>({width:1000,height:780}),watch(){}};
  if(name==='./bundled-resources')return {install:async()=>{}};
  if(name==='./setup-wizard')return {create:()=>({read:async()=>({completed:mode!=='onboarding'}),busy:()=>false,cancel(){}})};
  if(name==='node:fs')return {...fs,mkdirSync(){},mkdtempSync:()=>path.resolve('fixture/profile'),existsSync:()=>false};
  if(name==='node:child_process')return {spawn:(exe,args)=>{spawns.push({exe,args});const child=new EventEmitter();child.stdout=new PassThrough();child.stderr=new PassThrough();child.exitCode=null;setImmediate(()=>{if(mode==='failed'){child.stderr.write('native startup failed');child.exitCode=1;child.emit('exit',1);}else{child.stdout.write('Editor: http://127.0.0.1:3210/token/ui/?embedded=1\n');}});return child;}};
  if(name==='./asset-cache')return {create:()=>cache};
  if(name.startsWith('./'))return {create:()=>service};
  return require(name);
 };
 const filename=path.resolve(__dirname,'../main.js');
 vm.runInNewContext(fs.readFileSync(filename,'utf8'),{require:fakeRequire,__dirname:path.dirname(filename),process:{platform:'win32',env:{CREATOR_TEST_INSTANCE:'1',CREATOR_CONTROL_HIDDEN:hidden?'1':'0'},argv:[],stdout:{write(){}}},Buffer,URL,console,setTimeout,clearTimeout});
 await finished;
 const destination=windows.find(w=>w.kind==='destination');
 const sender=destination?.webContents;
 assert.ok(windows.every(w=>w.options.show===false));
 if(!hidden&&mode!=='cancel'){
  assert.equal(windows[0].menu,null);
  const mapped=mode==='valid'||mode==='failed'?['map transparent parent']:[];
  assert.deepEqual(events,['show splash',...mapped,'page loaded','show destination','destroy splash']);
  if(mapped.length){
   assert.equal(destination.getOpacity(),1);assert.equal(destination.ignoreMouse,false);
   assert.equal(destination.options.focusable,true);assert.equal(destination.options.skipTaskbar,false);
  }
 }
 return {handlers,destination,windows,events,spawns,event:{sender,senderFrame:sender?.mainFrame},relaunches};
}
for(const mode of ['missing','invalid','onboarding'])test(mode+' cache opens preparation without any Player process',async()=>{
 const r=await start(mode);assert.equal(r.spawns.length,0);assert.match(r.destination.loaded,/asset-setup\.html$/);assert(r.handlers.get('assets:setup-status')(r.event));
 assert.throws(()=>r.handlers.get('assets:setup-status')({...r.event,senderFrame:{url:r.destination.loaded}}),/不允许/);
 if(mode==='missing')await assert.rejects(r.handlers.get('assets:setup-restart')(r.event),/资源准备完成/);
});
test('valid cache passes only its catalog to the host',async()=>{const r=await start('valid');assert.equal(r.spawns.length,1);const args=r.spawns[0].args;assert(args.includes('--catalog-root'));assert(!args.includes('--bundles'));assert.match(r.destination.loaded,/^http:\/\/127\.0\.0\.1:/);});
test('failed cached preview returns to preparation without a sample retry',async()=>{const r=await start('failed');assert.equal(r.spawns.length,1);assert.match(r.destination.loaded,/asset-setup\.html$/);assert.match(r.handlers.get('assets:setup-status')(r.event),/native startup failed/);});
test('closing the splash during startup exits before launching the host',async()=>{
 const r=await start('cancel');
 assert.equal(r.spawns.length,0);
 assert.deepEqual(r.events,['show splash','hide splash','destroy splash','quit']);
});
test('hidden control sessions load the workbench without displaying a window',async()=>{
 const r=await start('valid',{hidden:true});
 assert.equal(r.windows.length,1);
 assert.deepEqual(r.events,['page loaded']);
});
