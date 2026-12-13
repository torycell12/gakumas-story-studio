'use strict';
const path = require('node:path');
const json = require('./project-store');
const portable = require('./project-package');
const tails = new Map();
// Serialize saves to the same destination in this process so optimistic hashes
// apply to the version produced by the previous save.
async function saving(file, fn) {
  const key = path.resolve(file).toLowerCase();
  const next = (tails.get(key) || Promise.resolve()).catch(()=>{}).then(fn);
  tails.set(key,next);
  try { return await next; } finally { if(tails.get(key) === next) tails.delete(key); }
}
function create(options) {
  const bundle = portable.create(options);
  function isPackage(file) {
    const ext = path.extname(file).toLowerCase();
    if(!['.json','.gssproj'].includes(ext)) throw Error('请选择 .gssproj 或 .json 工程');
    return ext === '.gssproj';
  }
  const guard = require('./write-guard').create(options.dataRoot).assertWritable;
  return {
    validate:json.validate,
    read:(file,opts)=>isPackage(file)?bundle.read(file,opts):json.read(file),
    write:(file,doc,expected)=>saving(file,()=>isPackage(file)?bundle.save(file,doc,expected,false):json.write(file,doc,expected,guard)),
    writeNew:(file,doc)=>saving(file,()=>isPackage(file)?bundle.save(file,doc,null,true):json.writeNew(file,doc,guard))
  };
}
module.exports={create};

