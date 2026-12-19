import React, { useState } from 'react';
import { ending } from '../run-end-model.mjs';
import { columns, crewLabel, firstLine, sortRuns, spendCell, statusLabel, stepLabel, todaySpend, tone, updatedCell } from './native-model.mjs';
import { useNow } from '../use-now.js';

function Header({ runs, visibleRuns, query, onFilter, newRun, runAction, notice }) {
  const [filtering, setFiltering] = useState(!!query);
  const spend = todaySpend(runs);
  const running = runs.filter(run => run.state === 'running');
  return <header>
    <h1 id="analyst-runs-heading">Runs</h1>
    <div className="analyst-commands" role="toolbar" aria-label="Run commands">
      <button className="primary" onClick={newRun}>New run</button>
      <button disabled={!running.length} onClick={() => running.forEach(run => runAction(run, 'pause'))}>Pause all</button>
      <button aria-pressed={filtering} onClick={() => { setFiltering(!filtering); if (filtering) onFilter(''); }}>Filter</button>
      <button disabled={!visibleRuns.length}
        onClick={() => visibleRuns.forEach(run => runAction(run, 'export'))}>Export transcripts</button>
      {spend && <span className="analyst-spend">Today: <strong>{spend}</strong></span>}
    </div>
    {filtering && <input type="search" aria-label="Filter runs" placeholder="Filter runs…" value={query} autoFocus
      onChange={event => onFilter(event.target.value)} />}
    <span className="sr-only" role="status">{notice}</span>
    {notice && <p className="analyst-notice" aria-hidden="true">{notice}</p>}
  </header>;
}

function AnalystRuns(props) {
  const { visibleRuns, active, open, loading, query, error } = props;
  const [sort, setSort] = useState({ key: 'updated', direction: 'desc' });
  const rows = sortRuns(visibleRuns, sort.key, sort.direction);
  const now = new Date(useNow(15000));
  const toggle = key => setSort(previous => ({ key, direction: previous.key === key && previous.direction === 'desc' ? 'asc' : 'desc' }));
  return <section className="analyst-runs" aria-labelledby="analyst-runs-heading" data-focus-region>
    <Header {...props} />
    <div className="analyst-table-scroll"><table aria-label="Recorded runs">
      <thead><tr>{columns.map(([key, label]) => <th key={key} scope="col" className={'col-' + key}
        aria-sort={sort.key === key ? (sort.direction === 'asc' ? 'ascending' : 'descending') : 'none'}>
        <button onClick={() => toggle(key)}>{key === 'status' ? <span className="sr-only">{label}</span> : label}
          {sort.key === key && <span aria-hidden="true">{sort.direction === 'asc' ? ' ▲' : ' ▼'}</span>}</button></th>)}</tr></thead>
      <tbody>{rows.map(run => <tr key={run.runId} className={active === run.runId ? 'selected' : undefined}>
        <td className="col-status"><span className={'status-dot tone-' + tone(run)} role="img" aria-label={statusLabel(run)} /></td>
        <th scope="row" className="col-goal">
          <button aria-current={active === run.runId ? 'true' : undefined} title={ending(run)?.text || undefined}
            onClick={() => open(run)}>{firstLine(run)}</button>
          <span className={'run-status tone-' + tone(run)}>{statusLabel(run)}</span></th>
        <td>{crewLabel(run)}</td><td>{stepLabel(run)}</td><td className="num">{spendCell(run)}</td><td className="num">{updatedCell(run, now)}</td>
      </tr>)}</tbody>
    </table></div>
    {!rows.length && <p role="status">{loading ? 'Loading runs…' : error ? 'Run history unavailable.'
      : query ? 'No matching runs.' : 'No runs yet. Choose New run to start.'}</p>}
  </section>;
}

// No Refresh button (QA-12): the table follows the core's run events and its regular check on its own.
export function nativeLayout({ newRun, visibleRuns, runs, active, open, loading, query, setQuery, error, section, runAction, notice, selectEditor }) {
  return {
    native: true,
    home: () => selectEditor('welcome'),
    runList: section === 'runs' && <AnalystRuns runs={runs} visibleRuns={visibleRuns} active={active} open={open} loading={loading}
      query={query} onFilter={setQuery} error={error} newRun={newRun} runAction={runAction} notice={notice} />
  };
}
