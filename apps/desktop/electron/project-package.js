'use strict';
const fs = require('node:fs/promises');
const {createReadStream} = require('node:fs');
const path = require('node:path');
const crypto = require('node:crypto');
const json = require('./project-store');
const {containedFile} = require('./asset-location');
const MAGIC = Buffer.from('GSSPROJ\n');
const HEADER = 48, MiB = 1024 ** 2, MAX_TOTAL = 64 * 1024 * MiB;
const uuid = /^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/i;
const digest = /^[a-f0-9]{64}$/;
const sha = bytes => crypto.createHash('sha256').update(bytes).digest('hex');
const mediaLimit = a => ['.mp4','.mov','.mkv','.webm'].includes(a.extension) ? 2048*MiB : 100*MiB;
function check(ok, message) { if (!ok) throw Error(message); }
async function fileHash(file) {
  const h = crypto.createHash('sha256');
  for await (const chunk of createReadStream(file)) h.update(chunk);
  return h.digest('hex');
}
async function readBytes(handle, position, size) {
  const buffer = Buffer.alloc(size);
  let n = 0;
  while (n < size) {
    const {bytesRead} = await handle.read(buffer,n,size-n,position+n);
    check(bytesRead, '工程包已截断');
    n += bytesRead;
  }
  return buffer;
}
async function writeBytes(handle, buffer) {
  let n = 0;
  while (n < buffer.length) n += (await handle.write(buffer,n,buffer.length-n)).bytesWritten;
}
function migrate(doc) {
  // Package document v2 declares mandatory extensions separately from optional fields.
  if (doc.version === 1) doc = {...doc,version:2,requiredFeatures:doc.requiredFeatures ?? []};
  check(doc.version === 2, '不支持的工程数据版本，请升级 GSS');
  check(Array.isArray(doc.requiredFeatures) && !doc.requiredFeatures.length,'工程需要当前 GSS 不支持的功能，请升级');
  return json.validate({...doc,version:1});
}
function references(state) {
  const found = new Map();
  function scan(value,label) {
    if (!value || typeof value !== 'object') return;
    for (const [key,v] of Object.entries(value)) {
      if ((/assetId$/i.test(key) || key === 'voice') && typeof v === 'string' && uuid.test(v)) {
        if (!found.has(v)) found.set(v,new Set());
        found.get(v).add(label);
      } else if (typeof v === 'object') scan(v,label);
    }
  }
  for (const d of state.dialogues) scan(d,'对白 '+d.id);
  const imageId = require('../ui/screen-media').imageAssetId(state.sceneId);
  if (imageId) scan({assetId:imageId},'基础场景');
  for (const o of state.objects) scan(o,'对象 '+o.id);
  for (const t of state.tracks) for (const c of t.clips) scan(c,'片段 '+c.id);
  return found;
}
function inside(parent,file) {
  const rel = path.relative(parent,file);
  return rel && !rel.startsWith('..'+path.sep) && rel !== '..' && !path.isAbsolute(rel);
}
function create({dataRoot, resolveFilm, files = {}}) {
  dataRoot = path.resolve(dataRoot);
  const guard = require('./write-guard').create(dataRoot).assertWritable;
  const library = require('./media-library').create(dataRoot);
  async function collect(input) {
    const doc = structuredClone(input), state = doc.state;
    json.validate(doc);
    state.projectId ??= crypto.randomUUID();
    const refs = references(state);
    const known = new Set(state.assets.map(a => a.id));
    const missing = [];
    function report(id,name,reason) {
      missing.push([id,name,...(refs.get(id)||['未上轨']),reason].join(' · '));
    }
    if ([...refs.keys()].some(id => !known.has(id))) {
      const shared = new Map((await library.listShared()).map(a => [a.id,a]));
      for (const id of refs.keys()) if (!known.has(id)) {
        if (shared.has(id)) state.assets.push(shared.get(id));
        else report(id,'共享素材','缺少素材记录');
      }
    }
    const entries = [], blobs = new Map();
    for (const a of state.assets.filter(a => a.scope)) {
      const origin = {...a};
      a.scope = 'project'; a.projectId = state.projectId;
      if (a.filmAudio?.contentSha256 && digest.test(a.filmAudio.contentSha256)) continue;
      try {
        const relocated=Object.hasOwn(files,a.id);
        const file = relocated ? files[a.id] : await library.locateFile(origin);
        if(relocated)check(path.extname(file).toLowerCase()===a.extension,'重新定位的媒体格式不同');
        else {
          const dir=origin.scope==='shared'?path.join(dataRoot,'shared'):path.join(dataRoot,'projects',origin.projectId);
          const expected=path.join(await fs.realpath(dataRoot),path.relative(dataRoot,dir),a.id+a.extension);
          check(path.relative(expected,file)==='','素材路径已经重定向');
        }
        const stat = await fs.stat(file);
        check(stat.isFile() && stat.size > 0 && stat.size <= mediaLimit(a),'媒体大小无效');
        const hash = await fileHash(file);
        if (a.filmAudio) {
          check(!a.filmAudio.originalLoop || a.filmAudio.originalLoop.sha256 === hash,'原始循环音频内容不符');
          a.filmAudio.contentSha256 = hash;
        } else {
          entries.push({id:a.id,size:stat.size,sha256:hash});
          if (!blobs.has(hash)) blobs.set(hash,{file,size:stat.size});
        }
      } catch (error) { report(a.id,a.source,error.message); }
    }
    check(!missing.length,'缺少工程素材或内容不匹配。按 ID 补齐素材库或提供媒体映射后另存：\n'+missing.join('\n'));
    json.validate(doc);
    const ids=state.assets.filter(a=>a.scope).map(a=>a.id.toLowerCase());
    check(new Set(ids).size===ids.length,'重复的媒体 ID');
    return {doc,entries,blobs};
  }
  async function save(file, input, expected, exclusive) {
    await json.assertSafeDestination(file);
    await guard(file);
    const {doc,entries,blobs} = await collect(input);
    const document = Buffer.from(json.serialize({...doc,version:2,requiredFeatures:doc.requiredFeatures ?? []}));
    const manifest = Buffer.from(JSON.stringify({document:{size:document.length,sha256:sha(document)},assets:entries}));
    const header = Buffer.alloc(HEADER);
    MAGIC.copy(header); header.writeUInt32LE(1,8); header.writeUInt32LE(manifest.length,12);
    Buffer.from(sha(manifest),'hex').copy(header,16);
    check(manifest.length <= 4*MiB && entries.reduce((s,e)=>s+e.size,0) <= MAX_TOTAL,'工程包超过容量限制');
    const temp = path.join(path.dirname(file),'.gss-'+crypto.randomUUID()+'.tmp');
    const output = await fs.open(temp,'wx');
    const sum = crypto.createHash('sha256');
    async function append(bytes) { sum.update(bytes); await writeBytes(output,bytes); }
    try {
      for (const bytes of [header,manifest,document]) await append(bytes);
      for (const [hash,{file:source,size}] of blobs) {
        const h = crypto.createHash('sha256');
        let count = 0;
        for await (const chunk of createReadStream(source)) {
          count += chunk.length;
          check(count <= size,'保存期间媒体发生变化');
          h.update(chunk); await append(chunk);
        }
        check(count === size && h.digest('hex') === hash,'保存期间媒体发生变化');
      }
      await output.sync(); await output.close();
      await guard(file);
      if (expected != null) check(await fileHash(file) === expected,'工程文件已被外部修改，请另存为');
      if (exclusive) await fs.link(temp,file);
      else await fs.rename(temp,file);
      return sum.digest('hex');
    } finally { await output.close(); await fs.unlink(temp).catch(e=>{if(e.code!=='ENOENT')throw e;}); }
  }
  async function read(file, {install=true, film=true}={}) {
    const input = await fs.open(file,'r');
    let stage;
    try {
      const stat = await input.stat();
      const header = await readBytes(input,0,HEADER);
      check(header.subarray(0,8).equals(MAGIC),'工程包标识无效');
      check(header.readUInt32LE(8) === 1,'不支持的容器版本，请升级 GSS');
      const length = header.readUInt32LE(12);
      check(length > 0 && length <= 4*MiB,'工程清单长度无效');
      const manifest = await readBytes(input,HEADER,length);
      check(sha(manifest) === header.subarray(16).toString('hex'),'工程清单校验失败');
      const {document,assets} = JSON.parse(manifest);
      check(Number.isSafeInteger(document?.size) && document.size > 0 && document.size <= 32*MiB,'工程文档长度无效');
      const bytes = await readBytes(input,HEADER+length,document.size);
      check(sha(bytes) === document.sha256,'工程文档校验失败');
      const doc = migrate(JSON.parse(bytes)), state = doc.state;
      const media = state.assets.filter(a => a.scope);
      const embedded = media.filter(a=>!a.filmAudio);
      const byId = new Map(embedded.map(a=>[a.id,a]));
      check(media.every(a=>a.scope==='project') && new Set(media.map(a=>a.id.toLowerCase())).size === media.length,'包内素材归属或 ID 无效');
      const present = new Set(state.assets.map(a=>a.id));
      for (const [id,uses] of references(state)) check(present.has(id),'缺少素材 '+id+' · '+[...uses].join(', '));
      check(Array.isArray(assets) && assets.length === embedded.length,'清单与工程素材数量不符');
      let position = HEADER+length+bytes.length, total = 0;
      const blobs = new Map(), rows = [];
      for (const entry of assets) {
        const a = byId.get(entry.id);
        check(a && a.scope === 'project' && digest.test(entry.sha256) && Number.isSafeInteger(entry.size) && entry.size > 0 && entry.size <= mediaLimit(a),'媒体清单条目无效');
        byId.delete(a.id);
        total += entry.size;
        const blob = blobs.get(entry.sha256);
        if (blob) check(blob.size === entry.size,'重复内容大小不符');
        else { blobs.set(entry.sha256,{position,size:entry.size}); position += entry.size; }
        rows.push({a,hash:entry.sha256});
      }
      check(total <= MAX_TOTAL && position === stat.size,'工程包长度无效或超过限制');
      const sum = crypto.createHash('sha256').update(header).update(manifest).update(bytes);
      if (install && media.length) {
        const projects = path.join(dataRoot,'projects');
        await json.assertSafeDestination(projects);
        await guard(projects);
        await fs.mkdir(dataRoot,{recursive:true});
        const realRoot = await fs.realpath(dataRoot);
        check(inside(realRoot,await require('./write-guard').resolvedTarget(projects)),'工程素材目录超出数据目录');
        await fs.mkdir(projects,{recursive:true});
        stage = await fs.mkdtemp(path.join(projects,'.gss-'));
      }
      for (const [hash,blob] of blobs) {
        const h = crypto.createHash('sha256');
        const output = stage ? await fs.open(path.join(stage,hash),'wx') : null;
        try {
          let offset=0;
          while(offset < blob.size) {
            const chunk=await readBytes(input,blob.position+offset,Math.min(MiB,blob.size-offset));
            offset+=chunk.length; sum.update(chunk); h.update(chunk);
            if (output) await writeBytes(output,chunk);
          }
          check(h.digest('hex') === hash,'媒体内容校验失败 '+hash);
        } finally { await output?.close(); }
      }
      const films = media.filter(a=>a.filmAudio);
      for (const a of films) {
        const {contentSha256,originalLoop} = a.filmAudio;
        check(digest.test(contentSha256) && (!originalLoop || originalLoop.sha256 === contentSha256),'游戏音频校验值无效');
      }
      if (install && film && films.length) {
        check(resolveFilm,'请先准备本地游戏音频批次');
        const ids=[...new Set(films.map(a=>a.filmAudio.catalogId))], sources=new Map();
        for(let i=0;i<ids.length;i+=100) for(const e of await resolveFilm(ids.slice(i,i+100))) sources.set(e.catalogId,e.file);
        for (const a of films) {
          const hash = a.filmAudio.contentSha256;
          const source = sources.get(a.filmAudio.catalogId);
          check(source,'游戏音频缺失 '+a.source);
          const size=(await fs.stat(source)).size;
          total+=size;
          check(size>0 && size<=mediaLimit(a) && total<=MAX_TOTAL,'恢复的媒体超过容量限制');
          const target = path.join(stage,hash);
          if (!blobs.has(hash)) {
            await fs.copyFile(source,target);
            check(await fileHash(target) === hash,'当前游戏批次音频内容不符 '+a.source);
            blobs.set(hash,{});
          } else check(await fileHash(source) === hash,'当前游戏批次音频内容不符 '+a.source);
          rows.push({a,hash});
        }
      }
      if (rows.length && install) await installRows(state,rows,stage);
      return {doc,hash:sum.digest('hex')};
    } finally {
      await input.close();
      if (stage) {
        for (const name of await fs.readdir(stage)) await fs.unlink(path.join(stage,name));
        await fs.rmdir(stage);
      }
    }
  }
  async function installRows(state,rows,stage) {
    const parent=path.dirname(stage), realParent=await fs.realpath(parent);
    let projectId=state.projectId;
    async function matches(dir) {
      try {
        if (path.relative(realParent,await fs.realpath(dir)) !== path.basename(dir)) return false;
        for (const {a,hash} of rows) {
          const target=path.join(dir,a.id+a.extension);
          if (!(await fs.lstat(target)).isFile() || await fileHash(await containedFile(dir,target)) !== hash) return false;
        }
        return true;
      } catch (e) { if(e.code==='ENOENT')return false; throw e; }
    }
    const original=path.join(parent,projectId);
    if (await matches(original)) return;
    // Publish a complete directory. Never populate another project's partial library.
    const prepared=await fs.mkdtemp(path.join(parent,'.install-'));
    try {
      for (const {a,hash} of rows) await fs.copyFile(path.join(stage,hash),path.join(prepared,a.id+a.extension),require('node:fs').constants.COPYFILE_EXCL);
      for (;;) {
        const dir=path.join(parent,projectId);
        await guard(dir);
        try { await fs.rename(prepared,dir); break; }
        catch (e) {
          if (!['EEXIST','ENOTEMPTY','EPERM','EACCES'].includes(e.code)) throw e;
          if (!(await fs.lstat(dir).catch(()=>null))) throw e;
          if (await matches(dir)) break;
          projectId=crypto.randomUUID();
        }
      }
    } finally {
      const names=await fs.readdir(prepared).catch(e=>{if(e.code==='ENOENT')return null;throw e;});
      if(names){for(const name of names)await fs.unlink(path.join(prepared,name));await fs.rmdir(prepared);}
    }
    if (projectId !== state.projectId) {
      for (const {clips} of state.tracks) for (const c of clips) if(c.lipSyncSource) {
        let sig; try { sig=JSON.parse(c.lipSyncSource.signature); } catch { continue; }
        if (Array.isArray(sig) && sig[0] === state.projectId) { sig[0]=projectId; c.lipSyncSource.signature=JSON.stringify(sig); }
      }
      state.projectId=projectId;
      for(const a of state.assets) if(a.scope) a.projectId=projectId;
    }
  }
  return {read,save};
}
module.exports={create,fileHash};

