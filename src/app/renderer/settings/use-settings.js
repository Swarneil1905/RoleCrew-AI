import { useEffect, useState } from 'react';
import { codeFonts, readSettings } from '../settings-model.mjs';

export const settingsKey = 'rolecrew.settings.v1';

export function readStoredSettings() {
  try { return readSettings(localStorage.getItem(settingsKey)); } catch { return readSettings(null); }
}

// Changes apply on the next render and are saved at once. Every patch goes back through the validator.
export function useSettings() {
  const [settings, set] = useState(readStoredSettings);
  useEffect(() => {
    document.documentElement.dataset.density = settings.density;
    // The code font replaces the mono token everywhere.
    document.documentElement.style.setProperty('--type-mono-font-family', codeFonts[settings.codeFont]);
    try { localStorage.setItem(settingsKey, JSON.stringify(settings)); } catch { /* Settings still apply when profile storage is unavailable. */ }
  }, [settings]);
  // Text size is the window zoom that Actual size returns to; only a new size resets a Ctrl+= zoom.
  useEffect(() => { globalThis.rolecrewWindow?.setTextSize(settings.textSize); }, [settings.textSize]);
  return [settings, patch => set(previous => readSettings(JSON.stringify({ ...previous, ...patch })))];
}
