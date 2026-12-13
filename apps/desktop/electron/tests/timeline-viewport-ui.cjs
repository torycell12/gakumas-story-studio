'use strict';
const assert=require('node:assert/strict');

module.exports=async function({win,fixture,load,js,snapshot}){
  const doc=structuredClone(fixture),duration=1500,at=18*60;
  doc.state.globalSettings.duration=duration;
  doc.state.current=at;
  await load(doc,'motion');
  const click=selector=>js('q('+JSON.stringify(selector)+').click()');
  const frames=()=>js('new Promise(r=>requestAnimationFrame(()=>requestAnimationFrame(r)))');
  const view=()=>js(`(()=>{
    const scroll=q('.timeline-scroll'),ruler=q('#ruler').getBoundingClientRect();
    return {left:ruler.left,width:ruler.width,scroll:scroll.scrollLeft,zoom:q('#zoom').value};
  })()`);
  await click('#tab-timeline');
  await js(`{const slider=q('#zoom'),scroll=q('.timeline-scroll');
    slider.value=6;slider.dispatchEvent(new Event('input',{bubbles:true}));
    const ruler=q('#ruler').getBoundingClientRect(),box=scroll.getBoundingClientRect();
    scroll.scrollLeft+=ruler.left+ruler.width*${at}/${duration}-(box.left+box.width*.65);}`);
  await frames();
  const before=await view();
  assert.ok(before.scroll>1000);
  await click('[data-track-menu="track-motion"]');
  await click('[data-track-gaze="look"]');
  await frames();
  const inserted=(await snapshot()).state;
  const selectedClip=s=>s.tracks.flatMap(t=>t.clips).find(c=>c.id===s.selectedClip);
  assert.equal(selectedClip(inserted).start,at);
  assert.equal(inserted.current,at);
  assert.deepEqual(await view(),before,'adding an animation clip should preserve the 18-minute viewport');

  await js("command('preview.seek',{time:3})");
  await click('#tab-assets');
  await js(`{const search=q('#asset-browser-search');search.value='still.png';search.dispatchEvent(new Event('input',{bubbles:true}));
    const d=new DataTransfer();q('[data-asset="picture"]').dispatchEvent(new DragEvent('dragstart',{bubbles:true,dataTransfer:d}));
    q('#tab-timeline').dispatchEvent(new DragEvent('dragenter',{bubbles:true,cancelable:true,dataTransfer:d}));}`);
  await frames();
  assert.deepEqual(await view(),before,'dragging from the asset tab should restore the same time range');
  const point=await js(`(()=>{const ruler=q('#ruler').getBoundingClientRect();
    const row=q('[data-clip="'+${JSON.stringify(inserted.selectedClip)}+'"]').closest('[data-track]').getBoundingClientRect();
    const x=Math.round(ruler.left+ruler.width*${at+2}/${duration}),y=Math.round(row.top+row.height/2);
    return {x,y,onTrack:!!document.elementFromPoint(x,y)?.closest('[data-track]'),time:Math.round((x-ruler.left)/ruler.width*${duration}*30)/30};
  })()`);
  assert.ok(point.onTrack,'the drop point should hit a visible track');
  const data={items:[{mimeType:'application/x-creator-asset',data:'picture'}],dragOperationsMask:1};
  for(const type of ['dragEnter','dragOver','drop']){
    await win.webContents.debugger.sendCommand('Input.dispatchDragEvent',{type,x:point.x,y:point.y,data});
  }
  await frames();
  const dropped=(await snapshot()).state;
  assert.equal(selectedClip(dropped).assetId,'picture');
  assert.equal(selectedClip(dropped).start,point.time);
  assert.equal(dropped.current,3);
  assert.deepEqual(await view(),before,'dropping the asset should preserve the visible time range');
  return 'passed';
};
