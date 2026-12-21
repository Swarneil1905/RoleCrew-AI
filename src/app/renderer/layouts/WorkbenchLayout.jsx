import React from 'react';
import { RunsSidebar } from '../frame/RunsSidebar.jsx';

// v0.3 Workbench (RD-05) has no editor tab strip: the rail picks the section and the runs list picks the run.
export function workbenchLayout(props) {
  const firstVisit = props.active === 'welcome' && !props.runs.length && !props.showEmptyList;
  const standalone = ['home', 'crews', 'review', 'connections', 'settings'].includes(props.section)
    || (props.section === 'runs' && (firstVisit || props.active === 'new'));
  return { sidebar: !standalone && props.layout.sidebarOpen && <RunsSidebar {...props} /> };
}
