'use strict';
const assert=require('node:assert/strict');

module.exports=async function({win,fixture,load,js,snapshot}){
  const frames=()=>js('new Promise(r=>requestAnimationFrame(()=>requestAnimationFrame(r)))');
  const click=selector=>js('q('+JSON.stringify(selector)+').click()');
  const exists=selector=>js('!!q('+JSON.stringify(selector)+')');
  const motion='[data-track="track-motion"]',face='[data-track="track-face"]';
  const actor=fixture.state.objects.find(o=>o.id==='ttmr');
  await load(fixture);
  const before=(await snapshot()).state;
  for(const id of ['track-motion','track-face']){
    assert.equal(await js(`q('[data-track-name="'+${JSON.stringify(id)}+'"]').textContent`),actor.name);
  }
  assert.equal(await js("q('[data-track-name=\"track-speech\"]').textContent"),fixture.state.dialogues[0].speaker);
  assert.equal(await exists(motion+' [data-group-toggle]'),false);
  assert.equal(await exists(motion+' [data-layer-resident]'),true);
  assert.equal(await exists(face+' [data-expression-add]'),true);
  assert.equal(await exists(face+' [data-layer-add]'),true);

  const toggle=face+' [data-group-toggle]';
  await click(toggle);
  assert.equal(await exists('[data-track="track-vowels"]'),false);
  await js(`q('${face}').scrollIntoView({block:'center'})`);await frames();
  const point=await js(`(()=>{const b=q('[data-clip="face"]').getBoundingClientRect();
    return {x:b.left+b.width/2,y:b.top+b.height/2};})()`);
  for(const type of ['mousePressed','mouseReleased']){
    await win.webContents.debugger.sendCommand('Input.dispatchMouseEvent',{type,...point,button:'left',clickCount:1});
  }
  assert.equal((await snapshot()).state.selectedClip,'face');
  await click(face+' [data-layer-resident]');
  assert.equal((await snapshot()).state.selected,'ttmr');
  assert.ok(await exists('#inspector #resident-add'));
  assert.deepEqual((await snapshot()).state.tracks,before.tracks);
  await click(face+' [data-layer-add]');await frames();
  await click('[data-expression-pick="asset-face-motion-fixture_smile_f"]');await frames();
  const after=(await snapshot()).state,added=after.tracks.find(t=>t.clips.some(c=>c.id===after.selectedClip));
  assert.equal(added.layerRole,'overlay');assert.equal(added.target,'ttmr');
  assert.ok(await exists('[data-track="'+added.id+'"]'));
  assert.equal(await js(`q('${toggle}').getAttribute('aria-expanded')`),'true');
  await js("command('history.undo')");
  assert.deepEqual((await snapshot()).state.tracks,before.tracks);

  // The resizable label column must fit all expression controls within a single track height.
  const size=dir=>js(`{for(let i=0;i<6;i++)q('#track-width-handle').dispatchEvent(new KeyboardEvent('keydown',{key:${JSON.stringify(dir)},bubbles:true}));}`);
  async function fits(){
    return js(`(()=>{const head=q('${face} .person-track-name'),box=head.getBoundingClientRect();
      const rect=e=>e.getBoundingClientRect(),controls=[...head.querySelectorAll('button')].map(rect);
      const title=rect(head.querySelector('[data-track-name]'));
      return box.height<=34&&title.width>=40&&[title,...controls].every(r=>r.left>=box.left&&r.right<=box.right+.5&&r.top>=box.top-.5&&r.bottom<=box.bottom+.5)
        &&controls.every((r,i)=>controls.slice(i+1).every(s=>r.right<=s.left+.5||s.right<=r.left+.5||r.bottom<=s.top+.5||s.bottom<=r.top+.5));})()`);
  }
  assert.ok(await fits(),'default label width');
  await size('ArrowLeft');assert.ok(await fits(),'narrow label width');await size('ArrowRight');
  return 'passed';
};
