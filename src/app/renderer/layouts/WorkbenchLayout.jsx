import React from 'react';
import { RunsSidebar } from '../frame/RunsSidebar.jsx';

// v0.3 Workbench (RD-05) has no editor tab strip: the rail picks the section and the runs list picks the run.
export function workbenchLayout(props) {
  return { sidebar: props.section !== 'crews' && props.layout.sidebarOpen && <RunsSidebar {...props} /> };
}
