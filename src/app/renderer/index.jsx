import '../design/styles.css';
import React from 'react';
import { createRoot } from 'react-dom/client';
import { Workbench } from './Workbench.jsx';
import { RunWorkspace } from './RunWorkspace.jsx';
import { RunControls } from './run-forms.jsx';
import { summarySpendLabel } from './ledger-model.mjs';
import { FirstLaunch } from './home/FirstLaunch.jsx';

function RunSpendControls(props) {
  return <div className="control-buttons">
    <span aria-label="Run spend">{summarySpendLabel(props.run.spentUsd)}</span>
    <RunControls {...props} />
  </div>;
}

createRoot(document.getElementById('root')).render(
  <FirstLaunch>
    <Workbench renderThread={props => <RunWorkspace {...props} />} renderRunControls={props => <RunSpendControls {...props} />} />
  </FirstLaunch>
);
