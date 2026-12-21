import React, { useState } from 'react';
import { Button, Card, Segmented, Switch } from '../../design/components.jsx';
import { ThemePreview } from '../../design/ThemePreview.jsx';
import { settingDefs, startViews } from '../settings-model.mjs';
import { Choice, themes } from './SettingRow.jsx';

const fileApprovals = settingDefs.find(def => def.id === 'fileApprovals');
const approvalOptions = settingDefs.find(def => def.id === 'modelApproval').options.map(([value, label]) => ({ value, label }));

function Row({ title, note, children }) {
  return <div className="general-row"><div><strong>{title}</strong><div>{note}</div></div>{children}</div>;
}

export function General({ settings, updateSettings, layout, updateLayout }) {
  const [error, report] = useState('');
  async function browse() {
    report('');
    try {
      const path = await window.rolecrewFolders.choose();
      if (path) updateSettings({ defaultWorkspace: path });
    } catch (reason) { report(reason.message || 'Could not open the folder picker. Enter a folder path instead.'); }
  }
  const policy = settings.modelApproval === 'never' ? 'New runs can make paid cloud calls without asking again.'
    : 'Applies to new runs. File permissions stay separate.';
  return <section className="general-settings" aria-label="General">
    <div><h2>General</h2><p>How RoleCrew starts, where crews work, and when it asks you.</p></div>
    <Card>
      <Row title="Start-up view" note="The screen RoleCrew opens to.">
        <label className="general-select rc-btn">
          {startViews.find(([key]) => key === settings.startView)[1]}<span aria-hidden="true">▾</span>
          <select aria-label="Start-up view" value={settings.startView} onChange={event => updateSettings({ startView: event.target.value })}>
            {startViews.map(([value, label]) => <option key={value} value={value}>{label}</option>)}
          </select>
        </label>
      </Row>
      <Row title="Default workspace" note="Prefilled in every new run.">
        <div className="general-workspace">
          <input className="rc-mono" aria-label="Default workspace" autoComplete="off" placeholder="Choose a folder" maxLength={260}
            value={settings.defaultWorkspace} onChange={event => updateSettings({ defaultWorkspace: event.target.value })} />
          {window.rolecrewFolders && <Button onClick={browse}>Browse</Button>}
        </div>
      </Row>
      {error && <p role="alert">{error}</p>}
    </Card>
    <Card>
      <div className="rc-label">Approvals</div>
      <Row title="Ask before sending to a model" note={policy}>
        <Segmented label="Ask before sending to a model" options={approvalOptions} value={settings.modelApproval}
          onChange={modelApproval => updateSettings({ modelApproval })} />
      </Row>
      <Row title={fileApprovals.label} note={fileApprovals.description} />
      <Row title="Confirm before stopping a run" note="A quick check before Stop run takes effect.">
        <Switch large label="Confirm before stopping a run" checked={settings.confirmStop} onChange={confirmStop => updateSettings({ confirmStop })} />
      </Row>
    </Card>
    <Card className="general-theme">
      <Row title="Theme" note="Native uses light by default." />
      <Choice name="Theme" value={layout.theme} options={themes} plain preview={theme => <ThemePreview theme={theme} />}
        onChange={theme => updateLayout({ theme })} />
    </Card>
  </section>;
}
