'use strict';

const { contextBridge, ipcRenderer } = require('electron');
const { resultSchemas } = require('../protocol/generated/protocol.ts');

const methods = new Set(Object.keys(resultSchemas).filter(method =>
  !['system.hello', 'system.shutdown', 'rpc.cancel'].includes(method)));

contextBridge.exposeInMainWorld('rolecrewDiagnostics', Object.freeze({
  read: () => ipcRenderer.invoke('rolecrew:diagnostics', 'read'),
  setEnabled: enabled => ipcRenderer.invoke('rolecrew:diagnostics', 'consent', enabled),
  copy: () => ipcRenderer.invoke('rolecrew:diagnostics', 'copy'),
  openFeedback: () => ipcRenderer.invoke('rolecrew:diagnostics', 'feedback')
}));

// The only file-system access the renderer gets: the OS folder dialog, returning just the chosen path.
contextBridge.exposeInMainWorld('rolecrewFolders', Object.freeze({
  choose: () => ipcRenderer.invoke('rolecrew:choose-folder')
}));

contextBridge.exposeInMainWorld('rolecrew', Object.freeze({
  request(method, params) {
    if (!methods.has(method)) return Promise.reject(new Error('Unknown protocol method.'));
    return ipcRenderer.invoke('rolecrew:request', method, params);
  },
  subscribe(listener) {
    if (typeof listener !== 'function') throw new TypeError('Expected an event listener.');
    const receive = (_event, batch) => listener(batch);
    ipcRenderer.on('rolecrew:batch', receive);
    return () => ipcRenderer.removeListener('rolecrew:batch', receive);
  },
}));
