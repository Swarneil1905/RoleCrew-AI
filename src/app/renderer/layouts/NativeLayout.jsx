import React, { useState } from 'react';
import { Button, Card, Chip, SearchField } from '../../design/components.jsx';
import { ending } from '../run-end-model.mjs';
import { columns, crewLabel, exportListed, firstLine, nativeStats, sortRuns, spendCell, statusLabel, stepLabel, tone, updatedCell } from './native-model.mjs';
import { useNow } from '../use-now.js';

function Header({ runs, visibleRuns, query, setQuery, newRun, client, runAction, setNotice, notice, now, loading, error }) {
  const [exporting, setExporting] = useState(false);
  async function exportRuns() {
    setExporting(true);
    try {
      if (visibleRuns.length === 1) return await runAction(visibleRuns[0], 'export');
      setNotice('Exporting transcripts…');
      setNotice(await exportListed(visibleRuns, item => client.request('runs.export', { runId: item.runId })));
    } finally { setExporting(false); }
  }
  const totals = nativeStats(runs, now);
  const metrics = [['needs', 'Needs you'], ['working', 'Working'], ['done', 'Done this week'], ['spent', 'Spent today']];
  return <>
    <header className="native-commands" aria-label="Run commands">
      <h1 id="analyst-runs-heading">Runs</h1>
      <SearchField label="Search runs" placeholder="Search runs" value={query} onChange={setQuery} />
      <Button disabled={exporting || !visibleRuns.length} aria-busy={exporting} title="Export transcripts for listed runs"
        onClick={exportRuns}>Export</Button>
      <Button variant="primary" onClick={() => newRun()}>New run</Button>
      {notice && <p className="analyst-notice" role="status">{notice}</p>}
    </header>
    <div className="native-metrics">
      {metrics.map(([id, label]) => <Card key={id} data-metric={id}><div>{label}</div>
        <strong>{loading || error ? 'Unknown' : totals[id]}</strong></Card>)}
    </div>
  </>;
}

const tones = { working: 'accent', done: 'success', waiting: 'waiting', danger: 'danger' };

function AnalystRuns(props) {
  const { visibleRuns, active, open, loading, query, error } = props;
  const [sort, setSort] = useState({ key: 'updated', direction: 'desc' });
  const rows = sortRuns(visibleRuns, sort.key, sort.direction);
  useNow(15000); // Refresh ages while idle. A new run may arrive between clock ticks.
  const now = new Date();
  const toggle = key => setSort(previous => ({ key, direction: previous.key === key && previous.direction === 'desc' ? 'asc' : 'desc' }));
  function move(event, index) {
    const next = { ArrowDown: index + 1, ArrowUp: index - 1, Home: 0, End: rows.length - 1 }[event.key];
    if (next == null) return;
    event.preventDefault();
    event.currentTarget.closest('tbody').querySelectorAll('button')[next]?.focus();
  }
  return <section className="rc analyst-runs" aria-labelledby="analyst-runs-heading" data-focus-region>
    <Header {...props} now={now} />
    <Card className="analyst-table-scroll"><table aria-label="Recorded runs" aria-busy={loading}>
      <thead><tr>{columns.map(([key, label]) => <th key={key} scope="col"
        aria-sort={sort.key === key ? (sort.direction === 'asc' ? 'ascending' : 'descending') : 'none'}>
        <button onClick={() => toggle(key)}>{label}</button></th>)}</tr></thead>
      <tbody>{rows.map((run, index) => <tr key={run.runId} className={active === run.runId ? 'selected' : undefined}>
        <td><Chip tone={tones[tone(run)]} dot>{statusLabel(run)}</Chip></td>
        <td><button aria-current={active === run.runId || undefined} title={ending(run)?.text || firstLine(run)}
          onKeyDown={event => move(event, index)} onClick={() => open(run, true)}>{firstLine(run)}</button></td>
        <td>{crewLabel(run)}</td><td>{stepLabel(run)}</td><td>{spendCell(run)}</td><td>{updatedCell(run, now)}</td>
      </tr>)}</tbody>
    </table>
    {!rows.length && <p role="status">{loading ? 'Loading runs…' : error ? 'Run history unavailable.'
      : query ? 'No matching runs.' : 'No runs yet. Choose New run to start.'}</p>}</Card>
  </section>;
}

export function nativeLayout(props) {
  const { active, section, navigation, selectEditor } = props;
  const runs = section === 'runs' && active !== 'new';
  return {
    native: true,
    compact: runs && (active === 'welcome' || navigation.summary),
    home: () => selectEditor('welcome'),
    runList: runs && <AnalystRuns {...props} />
  };
}
