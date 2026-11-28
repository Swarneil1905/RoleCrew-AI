'use strict';
const fs = require('node:fs');
const path = require('node:path');

const counters = ['sessions', 'uncleanExits', 'rendererFailures', 'coreReconnects'];
const failures = new Set(['abnormal-exit', 'crashed', 'oom', 'launch-failed', 'integrity-failure']);

function openDiagnostics(profile, release) {
  const file = path.join(profile, 'diagnostics-v1.json');
  const temporary = file + '.tmp';
  const version = /^\d+\.\d+\.\d+(?:-(?:alpha|beta|rc)\.\d+)?$/.test(release) ? release : 'unknown';
  let state = null;

  function save(next) {
    try {
      fs.writeFileSync(temporary, JSON.stringify(next), {mode:0o600, flag:'wx'});
      fs.renameSync(temporary, file);
      state = next;
    } finally {
      fs.rmSync(temporary, {force:true});
    }
  }
  function start(previous = {}) {
    const next = {enabled:true, sessionOpen:true};
    for (const key of counters) {
      const count = previous[key];
      next[key] = Number.isSafeInteger(count) && count >= 0 ? count : 0;
    }
    if (previous.sessionOpen === true) next.uncleanExits = Math.min(Number.MAX_SAFE_INTEGER, next.uncleanExits + 1);
    next.sessions = Math.min(Number.MAX_SAFE_INTEGER, next.sessions + 1);
    save(next);
  }
  try {
    fs.rmSync(temporary, {force:true}); // An interrupted write never establishes consent.
    const saved = JSON.parse(fs.readFileSync(file, 'utf8'));
    if (saved?.enabled === true) start(saved);
  } catch { /* Missing, unreadable, or corrupt consent leaves collection off. */ }

  function increment(key) {
    if (!state) return;
    try { save({...state, [key]:Math.min(Number.MAX_SAFE_INTEGER, state[key] + 1)}); }
    catch { /* A missing diagnostic receipt must not interrupt the workbench. */ }
  }
  function snapshot() {
    if (!state) return {enabled:false};
    return {enabled:true, report:{version, ...Object.fromEntries(counters.map(k=>[k,state[k]]))}};
  }
  return {
    snapshot,
    setEnabled(enabled) {
      if (typeof enabled !== 'boolean') throw new TypeError('Expected an opt-in choice.');
      if (!enabled) {
        fs.rmSync(temporary, {force:true});
        fs.rmSync(file, {force:true});
        state = null;
      }
      else if (!state) start();
      return snapshot();
    },
    coreReconnect() { increment('coreReconnects'); },
    rendererGone(reason) { if (failures.has(reason)) increment('rendererFailures'); },
    close() {
      if (!state) return;
      try { save({...state,sessionOpen:false}); } catch { /* Best effort on shutdown. */ }
    }
  };
}

module.exports = {openDiagnostics};
