'use strict';
const test=require('node:test'),assert=require('node:assert/strict');
const R=require('../../ui/dialogue-runs'),S=require('../../ui/story-timeline');
const line='<speaker=“制作人”>「你<style size="115%">还好</style>吗？」</speaker>「我」问。';
test('朗读者、嵌套样式和正文可无损往返',()=>{
  const {runs}=R.parse(line),text=R.plain(runs);
  assert.equal(text,'「你还好吗？」「我」问。');
  assert.deepEqual(R.parse(R.markup(runs)).runs,runs);
  assert.deepEqual(R.parts({speaker:'美铃',runs}),[{speaker:'制作人',text:'「你还好吗？」'},{speaker:'美铃',text:'「我」问。'}]);
  const changed=R.format(runs,1,7,{color:'#BBEECC'});assert.deepEqual(R.parts({speaker:'美铃',runs:changed}),R.parts({speaker:'美铃',runs}));
  assert.equal(R.plain(R.replace(changed,0,0,[{text:'嗯。'}])),'嗯。'+text);
});
test('未闭合与无效标签报告位置，正文可以包含尖括号',()=>{
  for(const s of ['<speaker="美铃">台词','<style size="450%">字</style>','<html>','</style>'])assert.throws(()=>R.parse(s),/第 \d+ 个字符/);
  assert.equal(R.plain(R.parse('&lt;speaker&gt;&amp;').runs),'<speaker>&');
});
test('剧情字幕覆盖整句，每段音频保留独立的起点和长度',()=>{
  const s={story:S.blank(),current:0,globalSettings:{fps:30,duration:4},dialogues:[{id:'d',speaker:'美铃',text:'test'}],tracks:['dialogue','audio'].map(type=>({type,id:type,clips:[{id:type,dialogue:'d',name:type,start:0,len:3}]}))};
  S.insertDialogue(s,'d',0,'u');const old=structuredClone(s);
  Object.assign(s.tracks[1].clips[0],{partIndex:0,partOffset:0,len:1,assetId:'a'});
  s.tracks[1].clips.push({id:'b',dialogue:'d',name:'b',start:0,len:1.5,partOffset:1.5,partIndex:1,assetId:'b'});
  s.story.units[0].before=.5;S.reflow(s,old);S.validateLayout(s);
  assert.deepEqual(s.tracks[1].clips.map(c=>[c.start,c.len]),[[.5,1],[2,1.5]]);
  assert.equal(s.tracks[0].clips[0].len,3.5);
});
