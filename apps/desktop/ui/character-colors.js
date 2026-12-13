(function(root,factory){
 if(typeof module==='object'&&module.exports)module.exports=factory(require('./dialogue-palette.json'));
 else root.CreatorCharacterColors=factory(root.CreatorDialoguePalette);
})(globalThis,presets=>{
 'use strict';
 const valid=x=>typeof x==='string'&&/^#[0-9a-f]{6}$/i.test(x);
 const custom=a=>valid(a?.nameColor)&&valid(a?.nameColorEnd);
 const normalize=x=>String(x||'').replace(/\s/g,'').toLowerCase();
 const names=new Map();
 for(const [id,entry] of Object.entries(presets))for(const name of [id,...entry.names])names.set(normalize(name),id);
 function code(a){
  const id=a?.assetId||a?.id;
  if(id==='asset-actor-1')return 'ttmr';
  if(id==='asset-actor-2')return 'fktn';
  const key=id?.startsWith('asset-actor-')&&id.slice(12);
  return Object.hasOwn(presets,key)?key:names.get(normalize(a?.source));
 }
 function paletteCode(a){const key=code(a);return presets[key]?.uses||key||'other';}
 function palette(a){return presets[paletteCode(a)].colors;}
 function defaults(a){return palette(a).slice(0,2);}
 function colors(a){return custom(a)?[a.nameColor,a.nameColorEnd]:defaults(a);}
 function character(s,speaker){
  const name=normalize(speaker);if(!name)return null;
  const assets=(s.assets||[]).filter(a=>a.type==='角色');
  const ids=new Set(assets.filter(a=>[a.alias,a.source].some(n=>n&&normalize(n)===name)).map(a=>a.id));
  for(const o of s.objects||[])if(o.type==='角色'&&normalize(o.name)===name)ids.add(o.assetId||(o.id==='ttmr'?'asset-actor-1':null));
  ids.delete(null);ids.delete(undefined);
  if(ids.size>1)return null;
  let id=[...ids][0];
  if(!id){
   const key=names.get(name);
   if(!key)return null;
   const matches=assets.filter(a=>code(a)===key);
   if(matches.length>1)return null;
   id=matches[0]?.id||(key==='ttmr'?'asset-actor-1':'asset-actor-'+key);
  }
  return id?(assets.find(a=>a.id===id)||{id,type:'角色'}):null;
 }
 function resolve(s,d){return custom(d)?[d.nameColor,d.nameColorEnd]:colors(character(s,d?.speaker));}
 function contrast(pair){const luminance=hex=>{const v=[1,3,5].map(i=>parseInt(hex.slice(i,i+2),16)/255).map(v=>v<=.04045?v/12.92:((v+.055)/1.055)**2.4);return .2126*v[0]+.7152*v[1]+.0722*v[2];};return (luminance(pair[0])+luminance(pair[1]))/2>.4?'#333333':'#ffffff';}
 function label(s,d){const a=character(s,d?.speaker);return custom(d)||custom(a)?contrast(resolve(s,d)):palette(a)[2];}
 function set(s,a,left,right){
  if(a?.type!=='角色')throw Error('仅角色素材支持姓名条颜色');
  const reset=left===null&&right===null;if(!reset&&(!valid(left)||!valid(right)))throw Error('姓名条颜色须为六位十六进制颜色');
  let target=s.assets.find(x=>x.id===a.id);
  if(reset){if(!target||target.nameColor===undefined&&target.nameColorEnd===undefined)return false;delete target.nameColor;delete target.nameColorEnd;return true;}
  if(target?.nameColor===left&&target?.nameColorEnd===right)return false;
  if(!target){target={...a};s.assets.push(target);}target.nameColor=left;target.nameColorEnd=right;return true;
 }
 return {valid,custom,code,paletteCode,palette,defaults,colors,character,resolve,label,contrast,set};
});
