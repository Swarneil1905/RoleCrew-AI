// v0.3 rail (RD-04), matching docs/design/mockups/v0.3/01-run. Home is the welcome page of Runs; Runs is on while a run is open.
export function railCurrent(section, active) { return section === 'runs' ? (active === 'welcome' ? 'home' : 'runs') : section; }
// Home closes New run too, so the rail never shows Runs on while Home's page is in front. Runs from Home reopens the last
// open run, else the most recently updated run, else starts New run, so the button always lands somewhere.
export function railSelect(id, { active, navigation, runs = [], setSection, dispatch, setCreating, newRun }) {
  setSection(id === 'home' ? 'runs' : id);
  if (id === 'home') { setCreating(false); dispatch({ type: 'welcome' }); return; }
  if (id !== 'runs' || active !== 'welcome') return;
  const time = run => Date.parse(run.updatedAt) || 0;
  const target = navigation.openRuns.at(-1)?.runId ?? [...runs].sort((a, b) => time(b) - time(a))[0]?.runId;
  if (target) dispatch({ type: 'openRun', runId: target }); else newRun();
}
