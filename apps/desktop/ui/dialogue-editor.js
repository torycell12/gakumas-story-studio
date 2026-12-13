(function(root){
  'use strict';
  const views=new Map(),R=root.CreatorDialogueRuns;
  function mount(panel,d,env){
    const prefs=views.get(env.key)||{tags:d.tagDraft!==undefined,range:[0,0]};
    views.set(env.key,prefs);if(views.size>128)views.delete(views.keys().next().value);
    panel.innerHTML='<div class="dialogue-tools"><button data-mode="rich">富文本</button><button data-mode="tags">标签</button><button data-voices>分段配音</button></div><div class="dialogue-body" id="dialogue-edit" role="textbox" aria-label="对白富文本" aria-multiline="true"></div><textarea class="dialogue-tags" aria-label="对白标签" maxlength="65536"></textarea><div class="dialogue-tools" data-format><select aria-label="选区字体"></select><label>颜色 <input type="color" value="#ffffff"></label><label>字号 <input type="number" value="100" min="50" max="200">%</label><input class="dialogue-reader" placeholder="朗读者" aria-label="选区朗读者"><button data-apply="speaker">指定朗读者</button><button data-clear>恢复继承</button></div><small role="status"></small>';
    const body=panel.querySelector('[role=textbox]'),tags=panel.querySelector('textarea'),tools=panel.querySelector('[data-format]'),status=panel.querySelector('small');
    const font=tools.querySelector('select'),color=tools.querySelector('[type=color]'),size=tools.querySelector('[type=number]'),reader=tools.querySelector('.dialogue-reader');
    font.add(new Option('选区字体',''));for(const [id,name] of Object.entries(R.fonts))font.add(new Option(name,id));
    body.contentEditable=env.locked?'false':'plaintext-only';tags.readOnly=!!env.locked;for(const e of tools.querySelectorAll('input,button,select'))e.disabled=!!env.locked;
    const voices=panel.querySelector('[data-voices]');voices.disabled=!!env.locked;voices.onclick=()=>env.voices();
    let active=false,composing=false,before=null,lastText=d.text;
    function start(){if(!before)before=env.snapshot();}
    function finish(){if(before&&active)env.history(before);before=null;active=false;}
    function write(runs,draft){
      start();active=true;
      if(draft!==undefined)d.tagDraft=draft;
      else{delete d.tagDraft;d.text=R.plain(runs);if(runs.some(r=>Object.keys(r).length>1))d.runs=runs;else delete d.runs;}
      lastText=d.text;env.update();
    }
    function paint(){
      body.replaceChildren();let speaker;
      for(const r of R.read(d)){
        const span=document.createElement('span');span.textContent=r.text;
        if(r.speaker&&r.speaker!==speaker){span.dataset.reader=r.speaker;span.title='朗读者：'+r.speaker;}
        speaker=r.speaker;span.style.fontFamily='"'+R.fonts[r.font||d.subtitleFont||'default']+'"';
        if(r.color)span.style.color=r.color;if(r.size)span.style.fontSize=r.size+'%';
        if(r.font||r.color||r.size){span.className='dialogue-override';span.title=[r.font&&R.fonts[r.font],r.size&&r.size+'%',r.color].filter(Boolean).join(' · ');}
        body.append(span);
      }
    }
    function selection(){
      const sel=getSelection();if(!sel.rangeCount)return prefs.range;
      const range=sel.getRangeAt(0);if(!body.contains(range.commonAncestorContainer))return prefs.range;
      function pos(node,off){const part=document.createRange();part.selectNodeContents(body);part.setEnd(node,off);return part.toString().length;}
      return prefs.range=[pos(range.startContainer,range.startOffset),pos(range.endContainer,range.endOffset)];
    }
    function select(range){
      const point=offset=>{for(const span of body.children){if(!span.firstChild)continue;if(offset<=span.textContent.length)return [span.firstChild,offset];offset-=span.textContent.length;}return [body,body.childNodes.length];};
      const r=document.createRange();r.setStart(...point(range[0]));r.setEnd(...point(range[1]));getSelection().removeAllRanges();getSelection().addRange(r);
    }
    function show(){
      body.hidden=prefs.tags;tags.hidden=!prefs.tags;tools.hidden=prefs.tags;
      for(const b of panel.querySelectorAll('[data-mode]'))b.setAttribute('aria-pressed',String((b.dataset.mode==='tags')===prefs.tags));
      paint();tags.value=d.tagDraft??R.markup(R.read(d));status.textContent=prefs.tags?'支持 speaker 和 style 标签，字号 50%–200%。':'选中文字可指定朗读者、字体、颜色或字号。';
      if(d.tagDraft!==undefined)try{R.parse(d.tagDraft);}catch(e){status.textContent=e.message+'（草稿已保留）';}
    }
    for(const b of panel.querySelectorAll('[data-mode]')){
      b.onmousedown=e=>e.preventDefault();b.onclick=()=>{
        const next=b.dataset.mode==='tags';if(next===prefs.tags)return;
        if(next)selection();else try{const {offsets}=R.parse(tags.value);prefs.range=[tags.selectionStart,tags.selectionEnd].map(p=>Math.max(0,offsets.filter(o=>o<=p).length-1));}catch(e){status.textContent=e.message+'，请补全标签后切换。';return;}
        finish();prefs.tags=next;show();
        if(next){tags.focus();const {offsets}=R.parse(d.tagDraft!==undefined?R.markup(R.read(d)):tags.value);tags.setSelectionRange(...prefs.range.map(i=>offsets[Math.min(i,offsets.length-1)]));}
        else{body.focus();select(prefs.range);}
      };
    }
    tags.oninput=()=>{try{const {runs}=R.parse(tags.value);write(runs);status.textContent='标签有效';}catch(e){write(null,tags.value);status.textContent=e.message+'（预览沿用有效内容）';}};
    tags.onblur=finish;
    let prior=null;
    body.onbeforeinput=e=>{if(!composing)prior=selection().slice();if(['insertParagraph','insertLineBreak'].includes(e.inputType)){e.preventDefault();document.execCommand('insertText',false,'\n');}};
    function changed(){
      const value=body.innerText.replaceAll('\r','');if(value===lastText)return;
      let a=0,oldEnd=lastText.length,end=value.length;
      const limit=prior?prior[0]:oldEnd;while(a<limit&&a<end&&lastText[a]===value[a])a++;
      while(oldEnd>Math.max(a,prior?.[1]||0)&&end>a&&lastText[oldEnd-1]===value[end-1]){oldEnd--;end--;}
      const inherit=R.slice(R.read(d),a,a+1)[0]||R.slice(R.read(d),Math.max(0,a-1),a)[0]||{};
      try{write(R.replace(R.read(d),a,oldEnd,[{...inherit,text:value.slice(a,end)}]));prefs.range=[end,end];paint();select(prefs.range);}
      catch(e){paint();status.textContent=e.message;}prior=null;
    }
    body.oncompositionstart=()=>{prior=selection().slice();composing=true;};body.oncompositionend=()=>{composing=false;changed();};
    body.oninput=()=>{if(!composing)changed();};body.onblur=()=>{selection();finish();};
    body.onmouseup=body.onkeyup=()=>{const [a,b]=selection(),runs=R.slice(R.read(d),a,Math.max(a+1,b));if(!runs.length)return;
      const r=runs[0];status.textContent=(r.speaker||d.speaker)+' · '+(r.font?R.fonts[r.font]:'继承字体')+' · '+(r.size?r.size+'%':'继承字号')+' · '+(r.color||'继承颜色');
    };
    body.onclick=e=>{const span=e.target.closest('[data-reader]');if(!span||e.offsetX>span.getBoundingClientRect().width-span.scrollWidth+Math.min(span.dataset.reader.length*14+12,100))return;
      const index=[...body.children].indexOf(span),runs=R.read(d);let end=index+1;while(end<runs.length&&runs[end].speaker===runs[index].speaker)end++;
      prefs.range=[R.plain(runs.slice(0,index)).length,R.plain(runs.slice(0,end)).length];select(prefs.range);};
    function apply(patch){
      const [a,b]=prefs.range;if(a===b){status.textContent='请先选中要修改的文字。';return;}
      try{write(R.format(R.read(d),a,b,patch));finish();paint();body.focus();select([a,b]);status.textContent='已更新选区';}catch(e){status.textContent=e.message;}
    }
    font.onchange=()=>apply({font:font.value||undefined});size.onchange=()=>apply({size:Number(size.value)});color.onchange=()=>apply({color:color.value.toUpperCase()});
    tools.querySelector('[data-apply]').onclick=()=>apply({speaker:reader.value.trim()||undefined});
    tools.querySelector('[data-clear]').onclick=()=>apply({font:undefined,color:undefined,size:undefined});
    show();
  }
  root.CreatorDialogueEditor={mount};
})(globalThis);
