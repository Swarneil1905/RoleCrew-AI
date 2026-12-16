import assert from 'node:assert/strict';
import { test } from 'node:test';
import { cardFor, edgeLabel, edgeLayout, LABEL_MAX, needsFit, roleOf } from '../../src/app/renderer/crew/crew-model.mjs';

// QA-11: an edge says what this agent does, from its role, not one default for every edge.
test('an agent role comes from its name, else from its instructions', () => {
  assert.equal(roleOf({ agent: 'researcher' }), 'research');
  assert.equal(roleOf({ agent: 'patch-reviewer' }), 'review');
  assert.equal(roleOf({ agent: 'critic' }), 'critique');
  assert.equal(roleOf({ agent: 'skeptic' }), 'critique');
  assert.equal(roleOf({ agent: 'market_analyst' }), 'analysis');
  assert.equal(roleOf({ agent: 'writer', access: 'write' }), 'write');
  assert.equal(roleOf({ agent: 'sam', instructions: 'Review the change patch-author proposed.' }), 'review');
  assert.equal(roleOf({ agent: 'sam', instructions: 'Find sources for each claim.' }), 'research');
  assert.equal(roleOf({ agent: 'helper' }), '');
});

test('edge labels differ by role in both modes', () => {
  const crew = [{ agent: 'researcher' }, { agent: 'reviewer' }, { agent: 'critic' }, { agent: 'writer', access: 'write' }, { agent: 'analyst' }];
  assert.deepEqual(crew.map(m => edgeLabel('delegation', m)),
    ['delegates research', 'reviews diff', 'critiques draft', 'delegates writing', 'delegates analysis']);
  assert.deepEqual(crew.map(m => edgeLabel('huddle', m)), ['researches', 'reviews', 'critiques', 'writes', 'analyses']);
  assert.equal(edgeLabel('delegation', { agent: 'helper' }), 'delegates a task');
  assert.equal(edgeLabel('huddle', { agent: 'helper' }), 'takes turns');
});

// QA-11: for crews up to 8 agents, no label overlaps another label or any card.
test('edge labels sit above their own card and never overlap each other or a card', () => {
  const card = { width: 176, height: 96 }, gap = 16, height = 18;
  const lead = { x: 760, top: 40, bottom: 40 + card.height };
  for (let count = 1; count <= 7; count++) {
    const rowWidth = count * card.width + (count - 1) * gap, left = lead.x - rowWidth / 2;
    const cards = Array.from({ length: count }, (_, i) => ({ x: left + card.width / 2 + i * (card.width + gap), top: lead.bottom + 128 }));
    const layout = edgeLayout(lead, cards);
    const boxes = layout.map(edge => ({ left: edge.label.x - LABEL_MAX / 2, right: edge.label.x + LABEL_MAX / 2,
      top: edge.label.y - height / 2, bottom: edge.label.y + height / 2 }));
    const rects = [{ left: lead.x - card.width / 2, right: lead.x + card.width / 2, top: lead.top, bottom: lead.bottom },
      ...cards.map(c => ({ left: c.x - card.width / 2, right: c.x + card.width / 2, top: c.top, bottom: c.top + card.height }))];
    const hit = (a, b) => a.left < b.right && b.left < a.right && a.top < b.bottom && b.top < a.bottom;
    boxes.forEach((box, i) => {
      boxes.slice(i + 1).forEach(other => assert.equal(hit(box, other), false, `labels ${i} overlap with ${count} subagents`));
      rects.forEach(rect => assert.equal(hit(box, rect), false, `label ${i} covers a card with ${count} subagents`));
    });
    layout.forEach((edge, i) => assert.match(edge.d, new RegExp(`^M ${lead.x} ${lead.bottom} C .* ${cards[i].x} ${cards[i].top}$`)));
  }
});

// QA-11: a card shows its model and access only; the worktree chip is for the writer; no model means the crew default.
test('a card shows the worktree only for a writer, and the crew default when it has no model', () => {
  const reader = cardFor({ agent: 'r', access: 'read' }, false, 'qwen3:8b');
  assert.deepEqual([reader.subtitle, reader.badges], ['qwen3:8b · crew default · Ollama', ['read only']]);
  const writer = cardFor({ agent: 'w', access: 'write', worktree: 'patch', model: 'llama3.1:8b' }, true, 'qwen3:8b');
  assert.deepEqual([writer.subtitle, writer.badges], ['llama3.1:8b · Ollama · main agent', ['writes', 'worktree patch']]);
  assert.equal(cardFor({ agent: 'x' }, false).subtitle, 'Ollama');
});

test('a crew wider than the canvas opens fitted; a narrower one opens at 100%, however tall', () => {
  assert.equal(needsFit({ width: 900, height: 300 }, { width: 445, height: 560 }), true);
  assert.equal(needsFit({ width: 400, height: 700 }, { width: 445, height: 560 }), false);
  assert.equal(needsFit({ width: 400, height: 300 }, { width: 445, height: 560 }), false);
});
