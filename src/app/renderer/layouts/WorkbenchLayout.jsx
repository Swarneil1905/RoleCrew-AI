import React from 'react';
import { RunsSidebar } from '../frame/RunsSidebar.jsx';
import { Tabs } from '../frame/controls.jsx';

export function workbenchLayout(props) {
  const { section, active, runs, navigation, selectEditor, close } = props;
  const items = section === 'runs' ? [
    { id: 'welcome', label: 'Welcome', icon: 'crews' },
    ...navigation.openRuns.map(({ runId }) => ({
      id: runId, label: runs.find(run => run.runId === runId)?.goal || runId, icon: 'runs', closable: true
    }))
  ] : [{ id: section, label: { settings: 'Settings', connections: 'Connections', crews: 'Crew setup' }[section], icon: section }];
  return {
    sidebar: props.layout.sidebarOpen && <RunsSidebar {...props} />,
    editorTabs: <div className="editor-tabs" data-focus-region>
      <Tabs label="Editor" items={items} active={section === 'runs' ? active : section}
        onSelect={id => { if (section === 'runs') selectEditor(id); }} onClose={close} />
    </div>
  };
}
