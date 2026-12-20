import '../design/styles.css';
import React from 'react';
import { createRoot } from 'react-dom/client';
import { Workbench } from './Workbench.jsx';
import { RunWorkspace } from './RunWorkspace.jsx';
import { RunControls } from './run-forms.jsx';
import { runSpendLabel } from './ledger-model.mjs';
import { FirstLaunch } from './home/FirstLaunch.jsx';

// Native shows the run's spend beside its actions; the v0.3 Workbench header doesn't (the status bar's budget shows it).
function RunSpendControls({ spend = true, ...props }) {
  return <div className="control-buttons">
    {spend && <span aria-label="Run spend">{runSpendLabel(props.run)}</span>}
    <RunControls {...props} />
  </div>;
}

createRoot(document.getElementById('root')).render(
  <FirstLaunch>
    <Workbench renderThread={props => <RunWorkspace {...props} />} renderRunControls={props => <RunSpendControls {...props} />} />
  </FirstLaunch>
);
