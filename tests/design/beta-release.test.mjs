import test from 'node:test';
import assert from 'node:assert/strict';
import { validateDraft } from '../../scripts/release/beta-draft.mjs';

const sha = 'b'.repeat(40);
const tag = 'v0.1.0-beta.1';
const names = ['RoleCrew-AI-0.1.0-beta.1-x64.exe','RoleCrew-0.1.0-beta.1.ps1'];
const draft = {id:8, tag_name:tag,target_commitish:sha,draft:true,prerelease:true,
  assets:names.map((name,i)=>({name,id:i+1,state:'uploaded',digest:'sha256:'+'c'.repeat(64),size:200}))};
test('a staged Windows beta binds the exact source, installer and signed receipt',()=>{
  const a = validateDraft(draft,tag,sha);
  assert.deepEqual(a.names,names);
  assert.equal(validateDraft({...draft,assets:[...draft.assets].reverse()},tag,sha).fingerprint,a.fingerprint);
  assert.notEqual(validateDraft({...draft,assets:draft.assets.map(x=>({...x,id:x.id+3}))},tag,sha).fingerprint,a.fingerprint);
});
test('a published release, moving branch, regular tag or extra asset cannot pass the release gate',()=>{
  for (const overrides of [{draft:false},{prerelease:false},{target_commitish:'main'},{assets:[]},
    {assets:[...draft.assets,{...draft.assets[0],name:'extra.exe'}]},
    {assets:draft.assets.map(x=>({...x,digest:null}))}]) {
    assert.throws(()=>validateDraft({...draft,...overrides},tag,sha));
  }
  assert.throws(()=>validateDraft(draft,'v0.1.0',sha));
});
