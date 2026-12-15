// Display names for crews and agents (QA-06). A single-model run has no crew file: its crew id is the model
// ("ollama:qwen3:8b") and its one agent is called "assistant", so the owner sees "Single agent" and the model name instead.
export const isSingleAgent = run => !run?.crewFile && (!run?.crewName || run.crewName === run.crewId)
  && /^[a-z]+:/.test(run?.crewId || '') && !run.crewId.startsWith('crew:');
export const crewDisplay = run => isSingleAgent(run) ? 'Single agent' : run.crewName || run.crewId.replace(/^crew:/, '');
export const agentDisplay = (agent, run) => isSingleAgent(run) && agent.name === 'assistant' ? agent.model || 'Agent' : agent.name;
export const agentNames = run => Object.fromEntries((run?.agents || []).map(agent => [agent.agentId, agentDisplay(agent, run)]));
