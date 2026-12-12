import React from 'react';
import { RunsSidebar } from '../frame/RunsSidebar.jsx';
import { Tabs } from '../frame/controls.jsx';
import { runTitle } from './native-model.mjs';

export function workbenchLayout(props) {
  const { section, active, runs, navigation, selectEditor, close, draftOpen } = props;
  const items = section === 'runs' ? [
    { id: 'welcome', label: 'Welcome', icon: 'crews' },
    ...draftOpen ? [{ id: 'new', label: 'New run', icon: 'runs', closable: true }] : [],
    ...navigation.openRuns.map(({ runId }) => ({
      id: runId, label: runTitle(runs.find(run => run.runId === runId)?.goal) || runId, icon: 'runs', closable: true
    }))
  ] : [{ id: section, icon: section,
    label: { settings: 'Settings', connections: 'Models', crews: 'Crew setup', review: 'Review', agents: 'Agents' }[section] }];
  return {
    sidebar: props.layout.sidebarOpen && <RunsSidebar {...props} />,
    editorTabs: <div className="editor-tabs" data-focus-region>
      <Tabs label="Editor" items={items} active={section === 'runs' ? active : section}
        onSelect={id => { if (section === 'runs') selectEditor(id); }} onClose={close} />
    </div>
  };
}
