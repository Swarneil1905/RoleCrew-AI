import { parse } from 'yaml';

// Frontmatter of an agent file: name, description, model and tools. A malformed header reads as empty, never throws.
export function agentHeader(markdown) {
  const match = /^---\r?\n([\s\S]*?)\r?\n---/.exec(markdown || '');
  if (!match) return {};
  try { const data = parse(match[1], { maxAliasCount: 0 }); return data && typeof data === 'object' ? data : {}; } catch { return {}; }
}

// The provider a model id names. 'inherit' or no model means the crew member's runtime decides.
export function modelProvider(model) {
  if (!model || model === 'inherit') return null;
  const id = String(model).toLowerCase();
  if (id.startsWith('ollama:') || /^[a-z0-9.-]+:[a-z0-9.-]+$/.test(id)) return 'ollama';
  if (/claude|sonnet|opus|haiku/.test(id)) return 'anthropic';
  if (/^gpt|^o\d|openai/.test(id)) return 'openai';
  if (/gemini/.test(id)) return 'gemini';
  if (/deepseek/.test(id)) return 'deepseek';
  if (/kimi|moonshot/.test(id)) return 'moonshot';
  return null;
}

const runtimeKinds = { ollama: 'model', codex: 'cli', acp: 'cli' };

// Where each agent is used, from saved crew YAML: crew name, role and the runtime the member runs on (default Ollama).
export function agentUsage(crews) {
  const usage = new Map();
  for (const crew of crews) {
    let data;
    try { data = parse(crew.yaml, { maxAliasCount: 0 }); } catch { continue; }
    const members = [data?.main && { ...data.main, role: 'main' }, ...(Array.isArray(data?.subagents) ? data.subagents : [])].filter(Boolean);
    for (const member of members) {
      if (typeof member?.agent !== 'string') continue;
      const runtime = typeof member.runtime === 'string' && member.runtime ? member.runtime : 'ollama';
      usage.set(member.agent, [...(usage.get(member.agent) || []), { crewId: crew.crewId, role: member.role || 'subagent',
        runtime, kind: runtimeKinds[runtime] || 'unknown', writes: member.access === 'write' }]);
    }
  }
  return usage;
}
