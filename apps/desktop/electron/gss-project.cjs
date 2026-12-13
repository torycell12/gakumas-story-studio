#!/usr/bin/env node
'use strict';
const fs = require('node:fs/promises');
const path = require('node:path');
const runtime = require('./runtime-paths');
const usage = 'pack <工程.json> <新包.gssproj> [--data 素材库] [--media 文件映射.json]\n'+
  'validate <工程.gssproj|工程.json>\nunpack <工程.gssproj> <新工程.json> --data 独立素材库';
async function run(args) {
  const [command,...rest] = args;
  const positional = [], options = new Map();
  for(let i=0;i<rest.length;i++) {
    if (!rest[i].startsWith('--')) { positional.push(path.resolve(rest[i])); continue; }
    const key = rest[i], value = rest[++i];
    if (!['--media','--data'].includes(key) || !value || value.startsWith('--') || options.has(key)) throw Error(usage);
    options.set(key,path.resolve(value));
  }
  const [source,destination] = positional;
  const count = command==='validate'?1:2;
  if(!['pack','unpack','validate'].includes(command)||positional.length!==count)throw Error(usage);
  if(command==='pack' && (!/\.json$/i.test(source)||! /\.gssproj$/i.test(destination)) ||
     command==='unpack' && (!/\.gssproj$/i.test(source)||! /\.json$/i.test(destination)||!options.has('--data')) ||
     options.has('--media') && command!=='pack')throw Error(usage);
  const dataRoot=options.get('--data') || runtime.data(), files=Object.create(null);
  const mapFile=options.get('--media');
  if(mapFile) {
    const map=JSON.parse(await fs.readFile(mapFile,'utf8'));
    if(!map||typeof map!=='object'||Array.isArray(map))throw Error('媒体映射需要 ID 到文件路径的 JSON 对象');
    for(const [id,file] of Object.entries(map)) files[id]=path.resolve(path.dirname(mapFile),file);
  }
  const store=require('./project-files').create({dataRoot,files});
  const {doc,hash}=await store.read(source,{install:command==='unpack',film:false});
  if(command==='validate') return {valid:true,sha256:hash,assets:doc.state.assets.length};
  return {file:destination,sha256:await store.writeNew(destination,doc)};
}
if (require.main===module) run(process.argv.slice(2)).then(result=>console.log(JSON.stringify(result)),e=>{console.error(e.message);process.exitCode=1;});
module.exports={run};

