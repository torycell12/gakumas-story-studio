(function(root,factory){
  if(typeof module==='object'&&module.exports)module.exports=factory();else root.CreatorDialogueRuns=factory();
})(globalThis,function(){
  'use strict';
  const fonts={default:'微软雅黑','noto-sans':'思源黑体','noto-serif':'思源宋体',wenkai:'霞鹜文楷'};
  const fields=['speaker','font','color','size'];
  const same=(a,b)=>fields.every(k=>a[k]===b[k]);
  function append(out,text,props){
    if(!text)return;
    if(out.length&&same(out.at(-1),props))out.at(-1).text+=text;
    else {const run={text};for(const k of fields)if(props[k]!==undefined)run[k]=props[k];out.push(run);}
  }
  const plain=runs=>runs.map(r=>r.text).join('');
  const read=d=>d.runs||[{text:d.text}];
  function validate(runs,text){
    if(!Array.isArray(runs)||runs.length>500||runs.some(r=>!r||typeof r.text!=='string'||!r.text||Object.keys(r).some(k=>k!=='text'&&!fields.includes(k))||
      r.font!==undefined&&!Object.hasOwn(fonts,r.font)||r.color!==undefined&&!/^#[a-fA-F0-9]{6}$/.test(r.color)||
      r.size!==undefined&&(!Number.isInteger(r.size)||r.size<50||r.size>200)||
      r.speaker!==undefined&&(typeof r.speaker!=='string'||!r.speaker.trim()||r.speaker.length>100))||plain(runs)!==text||text.length>500)throw Error('对白分段或样式无效');
  }
  function slice(runs,start,end){
    const out=[];let pos=0;
    for(const run of runs){append(out,run.text.slice(Math.max(0,start-pos),Math.max(0,end-pos)),run);pos+=run.text.length;}
    return out;
  }
  function replace(runs,start,end,insert){
    const out=[];for(const run of [...slice(runs,0,start),...insert,...slice(runs,end,Infinity)])append(out,run.text,run);
    validate(out,plain(out));return out;
  }
  function format(runs,start,end,patch){
    const selected=slice(runs,start,end).map(r=>({...r,...patch}));return replace(runs,start,end,selected);
  }
  const encode=s=>s.replaceAll('&','&amp;').replaceAll('<','&lt;').replaceAll('>','&gt;').replaceAll('"','&quot;');
  const entities={'&amp;':'&','&lt;':'<','&gt;':'>','&quot;':'"'};
  const decode=s=>s.replace(/&(amp|lt|gt|quot);/g,x=>entities[x]);
  function markup(runs){
    let result='',speaker;
    for(const r of runs){
      if(r.speaker!==speaker){if(speaker)result+='</speaker>';speaker=r.speaker;if(speaker)result+='<speaker="'+encode(speaker)+'">';}
      const attrs=[r.font&&'font="'+fonts[r.font]+'"',r.color&&'color="'+r.color+'"',r.size&&'size="'+r.size+'%"'].filter(Boolean);
      if(attrs.length)result+='<style '+attrs.join(' ')+'>';
      result+=encode(r.text);if(attrs.length)result+='</style>';
    }
    return result+(speaker?'</speaker>':'');
  }
  function parse(source){
    if(typeof source!=='string'||source.length>65536)throw Error('对白标签过长');
    let i=0,props={};const runs=[],stack=[],offsets=[0];let length=0;
    function error(msg){throw Error('第 '+(i+1)+' 个字符：'+msg);}
    while(i<source.length){
      if(source[i]!=='<'){
        const token=source.slice(i).match(/^&(amp|lt|gt|quot);/);
        const value=token?decode(token[0]):source[i];i+=token?token[0].length:1;
        append(runs,value,props);offsets[++length]=i;if(length>500)error('正文最多 500 个字符');continue;
      }
      const m=source.slice(i).match(/^<([^<>]*)>/);if(!m)error('标签缺少 >，正文中的 < 可写成 &lt;');
      const tag=m[1].trim().replace(/“([^”]*)”/g,'"$1"');
      if(tag.startsWith('/')){
        const last=stack.pop();if(!last||tag!=='/'+last.name)error('关闭标签不匹配');props=last.props;
      }else{
        const name=tag.match(/^(speaker|style)\b/)?.[1];if(!name||stack.length>=8)error('未知标签或嵌套过深');
        stack.push({props,name});props={...props};let rest=tag.slice(name.length).trim();
        if(name==='speaker'){
          const v=rest.match(/^=\s*"([^"]+)"$/);if(!v||stack.slice(0,-1).some(t=>t.name==='speaker'))error('请使用 <speaker="朗读者">');props.speaker=decode(v[1]);
        }else{
          if(!rest)error('样式缺少属性');
          const seen=new Set();while(rest){
            const v=rest.match(/^(font|size|color)\s*=\s*"([^"]+)"(?:\s+|$)/);if(!v||seen.has(v[1]))error('样式属性无效或重复');seen.add(v[1]);rest=rest.slice(v[0].length);
            if(v[1]==='font'){props.font=Object.keys(fonts).find(k=>k===v[2]||fonts[k]===v[2]);if(!props.font)error('未知字体');}
            else if(v[1]==='size'){if(!/^\d+%$/.test(v[2])||parseInt(v[2])<50||parseInt(v[2])>200)error('字号范围是 50%–200%');props.size=parseInt(v[2]);}
            else{if(!/^#[a-f\d]{6}$/i.test(v[2]))error('颜色格式为 #RRGGBB');props.color=v[2].toUpperCase();}
          }
        }
      }
      i+=m[0].length;
    }
    if(stack.length)error('缺少 </'+stack.at(-1).name+'>');validate(runs,plain(runs));return {runs,offsets};
  }
  function parts(d){
    const out=[];for(const r of read(d)){const speaker=r.speaker||d.speaker;if(out.length&&out.at(-1).speaker===speaker)out.at(-1).text+=r.text;else out.push({speaker,text:r.text});}return out;
  }
  function packet(d){return d.runs?.some(r=>r.font||r.color||r.size)?d.runs.map(({text,font,color,size})=>({text,font:font||d.subtitleFont||'default',color:color||'',size:size||100})):undefined;}
  return {fonts,plain,read,validate,slice,replace,format,markup,parse,parts,packet};
});
