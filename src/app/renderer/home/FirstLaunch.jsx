import React, { useState } from 'react';
import { LayoutChooser } from './LayoutChooser.jsx';
import { defaultLayout, selectLayout } from '../workbench-state.js';

const navigationKey = 'rolecrew.workbench.navigation.v1';
export const layoutKey = 'rolecrew.workbench.layout.v1';
const read = () => { try { return localStorage.getItem(layoutKey); } catch { return 'unavailable'; } };

// Shows the chooser once, before the first layout is stored. The Workbench then starts from the stored choice.
export function FirstLaunch({ children }) {
  const [pending, setPending] = useState(() => new URLSearchParams(location.search).get('firstLaunch') === '1' && read() === null);
  function choose(layout) {
    // Native starts on Home; Workbench keeps its Welcome tab.
    try {
      if (layout === 'native') localStorage.setItem(navigationKey, JSON.stringify({ version: 1, section: 'home', openRuns: [], activeRunId: null }));
      localStorage.setItem(layoutKey, JSON.stringify(selectLayout(defaultLayout, layout)));
    } catch { /* The choice applies for this session only. */ }
    setPending(false);
  }
  return pending ? <LayoutChooser onChoose={choose} /> : children;
}
