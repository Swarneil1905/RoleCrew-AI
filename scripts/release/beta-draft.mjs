import assert from 'node:assert/strict';
import {createHash} from 'node:crypto';
import {execFileSync} from 'node:child_process';
import {appendFileSync, closeSync, createReadStream, mkdirSync, openSync} from 'node:fs';
import {join} from 'node:path';
import {pathToFileURL} from 'node:url';

export function validateDraft(release, tag, sha) {
  assert.match(tag, /^v(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)-beta\.(0|[1-9]\d*)$/);
  assert.match(sha,/^[a-f0-9]{40}$/);
  assert.ok(release && release.draft === true && release.prerelease === true,'Expected an unpublished prerelease draft');
  assert.equal(release.tag_name,tag);
  assert.equal(release.target_commitish,sha,'Draft must target the full main SHA');
  assert.ok(Number.isSafeInteger(release.id) && release.id>0);
  const version = tag.slice(1);
  const names = ['RoleCrew-AI-'+version+'-x64.exe','RoleCrew-'+version+'.ps1'];
  assert.equal(release.assets.length,names.length,'Stage only the signed installer and versioned receipt');
  const identities = names.map(name=>{
    const asset = release.assets.find(a=>a.name===name);
    assert.ok(asset && asset.state==='uploaded' && asset.size>0 && Number.isSafeInteger(asset.id));
    assert.match(asset.digest,/^sha256:[0-9a-f]{64}$/);
    return [asset.name,asset.id,asset.digest];
  });
  return {names, fingerprint:createHash('sha256').update(JSON.stringify([release.id,tag,sha,identities])).digest('hex')};
}

export function requireReleaseChecks(sha,latestPush) {
  for (const workflow of ['ci.yml','windows-package.yml','windows-update.yml','user-guide.yml']) {
    const run=latestPush(workflow);
    assert.ok(run && run.head_sha===sha && run.head_branch==='main' && run.event==='push' &&
      run.status==='completed' && run.conclusion==='success',workflow+' must pass on this exact push to main');
  }
}

async function main() {
  const {BETA_TAG:tag,GITHUB_SHA:sha,GITHUB_REPOSITORY:repo,GITHUB_REF:ref} = process.env;
  const mode = process.argv[2];
  assert.ok(mode==='stage' || mode==='publish');
  assert.equal(ref,'refs/heads/main');
  assert.match(tag,/^v\d+\.\d+\.\d+-beta\.\d+$/);
  const api = (...args)=>JSON.parse(execFileSync('gh',['api',...args],{encoding:'utf8'}));
  const endpoint = 'repos/'+repo;
  assert.equal(api(endpoint+'/git/ref/heads/main').object.sha,sha,'Main advanced: restage the current candidate');
  const matching = api(endpoint+'/git/matching-refs/tags/'+tag);
  assert.ok(!matching.some(r=>r.ref==='refs/tags/'+tag),'The draft must use an unused release tag');
  // Filter each page in gh so an old release's notes and assets never enter the local buffer.
  const ids=execFileSync('gh',['api','--paginate',endpoint+'/releases?per_page=100','--jq',
    '.[] | select(.tag_name=='+JSON.stringify(tag)+') | .id'],{encoding:'utf8'}).trim();
  assert.match(ids,/^\d+$/,'Stage exactly one GitHub prerelease draft for this tag');
  const release=api(endpoint+'/releases/'+ids,'--jq',
    '{id,tag_name,target_commitish,draft,prerelease,assets:[.assets[]|{name,id,state,digest,size}]}');
  const {names,fingerprint} = validateDraft(release,tag,sha);
  requireReleaseChecks(sha, workflow => api(endpoint+'/actions/workflows/'+workflow+'/runs?branch=main&event=push&head_sha='+sha+'&per_page=1').workflow_runs[0]);
  if (mode==='publish') {
    assert.equal(fingerprint,process.env.VERIFIED_FINGERPRINT,'Staged assets changed after installation');
    const published=api('--method','PATCH',endpoint+'/releases/'+release.id,'-F','draft=false','-F','prerelease=true','-f','make_latest=false');
    assert.equal(published.draft,false);
    assert.equal(api(endpoint+'/git/ref/tags/'+tag).object.sha,sha,'Published tag differs from verified main');
    console.log(published.html_url);
    return;
  }
  mkdirSync('candidate');
  for(const name of names) {
    const asset=release.assets.find(a=>a.name===name);
    const file=join('candidate',name);
    const fd=openSync(file,'wx');
    try { execFileSync('gh',['api','-H','Accept: application/octet-stream',endpoint+'/releases/assets/'+asset.id],{stdio:['ignore',fd,'inherit']}); }
    finally { closeSync(fd); }
    const checksum=createHash('sha256');
    for await(const chunk of createReadStream(file)) checksum.update(chunk);
    assert.equal('sha256:'+checksum.digest('hex'),asset.digest,'Downloaded asset digest mismatch');
  }
  appendFileSync(process.env.GITHUB_OUTPUT,'fingerprint='+fingerprint+'\n');
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) await main();
