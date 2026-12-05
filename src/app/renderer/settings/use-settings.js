import { useEffect, useState } from 'react';
import { readSettings } from '../settings-model.mjs';

export const settingsKey = 'rolecrew.settings.v1';

export function readStoredSettings() {
  try { return readSettings(localStorage.getItem(settingsKey)); } catch { return readSettings(null); }
}

// Changes apply on the next render and are saved at once. Every patch goes back through the validator.
export function useSettings() {
  const [settings, set] = useState(readStoredSettings);
  useEffect(() => {
    document.documentElement.dataset.density = settings.density;
    try { localStorage.setItem(settingsKey, JSON.stringify(settings)); } catch { /* Settings still apply when profile storage is unavailable. */ }
  }, [settings]);
  return [settings, patch => set(previous => readSettings(JSON.stringify({ ...previous, ...patch })))];
}
