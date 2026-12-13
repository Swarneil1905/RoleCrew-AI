'use strict';

const { contextBridge, ipcRenderer } = require('electron');
const { resultSchemas } = require('../protocol/generated/protocol.ts');

const methods = new Set(Object.keys(resultSchemas).filter(method =>
  !['system.hello', 'system.shutdown', 'rpc.cancel'].includes(method)));

contextBridge.exposeInMainWorld('rolecrewDiagnostics', Object.freeze({
  read: () => ipcRenderer.invoke('rolecrew:diagnostics', 'read'),
  setEnabled: enabled => ipcRenderer.invoke('rolecrew:diagnostics', 'consent', enabled),
  copy: () => ipcRenderer.invoke('rolecrew:diagnostics', 'copy'),
  openFeedback: () => ipcRenderer.invoke('rolecrew:diagnostics', 'feedback'),
  openLogs: () => ipcRenderer.invoke('rolecrew:diagnostics', 'logs')
}));

// The only file-system access the renderer gets: the OS folder dialog, returning just the chosen path.
contextBridge.exposeInMainWorld('rolecrewFolders', Object.freeze({
  choose: () => ipcRenderer.invoke('rolecrew:choose-folder')
}));

// Zoom and full screen for the View menu; main applies them to this window only.
contextBridge.exposeInMainWorld('rolecrewWindow', Object.freeze({
  ...Object.fromEntries(['zoomIn', 'zoomOut', 'zoomReset', 'fullScreen'].map(action => [action, () => ipcRenderer.invoke('rolecrew:window', action)])),
  setTextSize: percent => ipcRenderer.invoke('rolecrew:window', 'textSize', percent)
}));

contextBridge.exposeInMainWorld('rolecrew', Object.freeze({
  request(method, params) {
    if (!methods.has(method)) return Promise.reject(new Error('Unknown protocol method.'));
    // Electron prefixes a rejected invoke with "Error invoking remote method ...". Owners see only the core's sentence.
    return ipcRenderer.invoke('rolecrew:request', method, params).catch(error => {
      throw new Error(String(error?.message || '').replace(/^Error invoking remote method '[^']*': (?:[A-Za-z]*Error: )?/, '')
        || 'Something went wrong. Details are in the log.');
    });
  },
  subscribe(listener) {
    if (typeof listener !== 'function') throw new TypeError('Expected an event listener.');
    const receive = (_event, batch) => listener(batch);
    ipcRenderer.on('rolecrew:batch', receive);
    return () => ipcRenderer.removeListener('rolecrew:batch', receive);
  },
}));
