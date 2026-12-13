'use strict';
const assert=require('node:assert/strict');

module.exports=async function({win,js,fixture,load,snapshot}){
  const send=(method,params)=>win.webContents.debugger.sendCommand(method,params);
  const settled=()=>js('new Promise(r=>requestAnimationFrame(()=>requestAnimationFrame(r)))');
  async function key(key,code,keyCode,modifiers=0){
    for(const type of ['rawKeyDown','keyUp'])
      await send('Input.dispatchKeyEvent',{type,key,code,windowsVirtualKeyCode:keyCode,modifiers});
    await settled();
  }
  const tab=(back=false)=>key('Tab','Tab',9,back?8:0);
  const mouse=(type,p,buttons=0)=>send('Input.dispatchMouseEvent',{
    type,x:p.x,y:p.y,button:type==='mouseMoved'?'none':'left',buttons,clickCount:type==='mouseMoved'?0:1
  });
  const focusId=()=>js('document.activeElement.id');
  const openModal=()=>js("!q('#overlay').classList.contains('hidden')");
  await load(fixture,'motion');
  await js("q('#clip-start').closest('details').open=true;q('#clip-start').focus();q('#clip-start').select()");
  await send('Input.insertText',{text:'1'});
  await tab();
  assert.equal(await focusId(),'clip-length','Tab after editing start should commit and focus length');
  assert.equal((await snapshot()).state.tracks.flatMap(t=>t.clips).find(c=>c.id==='motion').start,1);
  await tab(true);
  assert.equal(await focusId(),'clip-start');
  assert.equal(await openModal(),false);

  await js("q('#clip-name').focus();q('#clip-name').select()");
  await send('Input.insertText',{text:'焦点测试'});
  await tab();
  assert.equal(await focusId(),'clip-start','renaming redraws the whole inspector');
  assert.equal(await js("q('#clip-name').value"),'焦点测试');
  await js("q('#clip-name').focus();q('#clip-name').select()");
  assert.equal(await js("q('#clip-name').value.slice(q('#clip-name').selectionStart,q('#clip-name').selectionEnd)"),'焦点测试');
  assert.equal(await js("fixtureMenu('copy');window.fixtureEdit"),'copy');
  await js(`{const code=q('.clip-motion-original code');const range=document.createRange();range.selectNodeContents(code);
    q('#clip-name').blur();window.getSelection().removeAllRanges();window.getSelection().addRange(range);window.fixtureEdit=null;}`);
  assert.ok(await js("window.getSelection().toString().length>0"));
  assert.equal(await js("fixtureMenu('copy');window.fixtureEdit"),'copy');
  await js('window.getSelection().removeAllRanges()');

  await load(fixture,'subtitle');
  await js("q('#dialogue-speaker-choice').focus()");
  await key('End','End',35);
  assert.equal(await focusId(),'dialogue-speaker-choice','select change must preserve focus');
  await tab();
  assert.equal(await focusId(),'dialogue-speaker-edit');
  await js("q('#inspector-add').focus()");
  await tab();
  assert.equal(await openModal(),false);

  // Zoom controls and the ruler share a panel but have different Tab behavior.
  await js("q('#tab-timeline').click();q('#zoom-in').focus()");
  await tab();
  assert.equal(await openModal(),false);
  async function tickPoint(selector){
    return js(`(()=>{
      const area=q('.timeline-scroll').getBoundingClientRect(),label=q('.ruler-label').getBoundingClientRect();
      for(const el of document.querySelectorAll(${JSON.stringify(selector)})){
        const r=el.getBoundingClientRect(),x=r.left+r.width*.6,y=r.top+r.height*.55;
        if(x>label.right+4&&x<area.right-30&&document.elementFromPoint(x,y)===el)
          return {x,y,frame:Number(el.dataset.rulerFrame)};
      }
      throw Error('No visible '+${JSON.stringify(selector)});
    })()`);
  }
  let point=await tickPoint('.ruler-tick');
  await mouse('mousePressed',point,1);await mouse('mouseReleased',point);
  let state=(await snapshot()).state;
  assert.equal(Math.round(state.current*state.globalSettings.fps),point.frame);
  assert.equal(await focusId(),'timeline-panel','ruler click must focus the canvas');
  await tab();assert.equal(await openModal(),true);
  await key('Escape','Escape',27);

  const framePixels=state.globalSettings.duration*state.globalSettings.fps*12;
  await js(`{const z=q('#zoom');z.value=Number(z.value)+Math.log2(${framePixels}/q('#ruler').getBoundingClientRect().width);
    z.dispatchEvent(new Event('input',{bubbles:true}));}`);
  await settled();
  point=await tickPoint('.ruler-frame-tick');
  await mouse('mousePressed',point,1);
  await mouse('mouseMoved',{x:point.x+1,y:point.y},1);
  state=(await snapshot()).state;
  assert.equal(Math.round(state.current*state.globalSettings.fps),point.frame);
  const end={x:point.x+25,y:point.y};
  await mouse('mouseMoved',end,1);await mouse('mouseReleased',end);
  const after=(await snapshot()).state.current;
  assert.ok(after>state.current,'dragging from a number scrubs continuously');
  assert.equal(await js("window.getSelection().toString()"),'');
  assert.equal(await js("getComputedStyle(q('.ruler-tick')).userSelect"),'none');
  assert.equal(await js("getComputedStyle(q('#dialogue-speaker-edit')).userSelect"),'text');
  await js("q('#fit-timeline').click()");
  return 'passed';
};
