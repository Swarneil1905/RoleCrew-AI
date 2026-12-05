// The three CLI agents RoleCrew can drive. `check` is the name system.checks uses for the row.
// Each CLI signs in with its own account; RoleCrew only runs the fixed status commands in the core and never reads those credentials.
export const cliAgents = [
  { id: 'claude-code', name: 'Claude Code', check: 'Claude Code', signIn: 'claude auth login',
    install: 'https://code.claude.com/docs/en/setup' },
  { id: 'codex', name: 'Codex', check: 'Codex', signIn: 'codex login',
    install: 'https://developers.openai.com/codex/cli' },
  { id: 'gemini-cli', name: 'Gemini CLI', check: 'Gemini CLI', signIn: 'gemini',
    install: 'https://github.com/google-gemini/gemini-cli', signInNote: 'Run it once and choose a sign-in method.' },
];

export const accountNote = 'Each CLI uses its own account and billing. RoleCrew starts the CLI on this computer and never sees its sign-in or keys.';

const labels = { ready: 'Ready', missing: 'Not installed', 'needs-sign-in': 'Needs sign-in', unknown: 'Not checked' };

// One row per CLI, in a fixed order, from the SetupChecks result of system.checks.
export function cliRows(checks) {
  return cliAgents.map(agent => {
    const found = checks?.find(check => check.name === agent.check);
    const state = !found ? 'unknown' : found.status === 'found' ? 'ready' : found.status === 'needs_sign_in' ? 'needs-sign-in' : 'missing';
    const version = found?.available ? found.detail : '';
    return { ...agent, state, label: labels[state], version, detail: found?.detail || '' };
  });
}
