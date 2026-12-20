// The v0.3 component gallery (RD-03). It must match docs/design/mockups/v0.3/00-components pixel for pixel;
// the v0.3 gate checks it. Test-only: it lives under tests/ and never ships.
import '../../../src/app/design/styles.css';
import React, { useState } from 'react';
import { createRoot } from 'react-dom/client';
import {
  AgentTile, ApprovalCard, Button, CanvasToolbar, Card, Chip, CommandSearch, Composer, Connector, Count, EdgeLabel, Kbd,
  ModelStrength, NodeCard, ROLES, SearchField, Segmented, Switch, Tabs, ThoughtChain, TILE_SIZES, TypingDots,
} from '../../../src/app/design/components.jsx';

const Section = ({ title, gap = 12, children }) =>
  <section style={{ display: 'flex', flexDirection: 'column', gap }}><h2 className="rc-label">{title}</h2>{children}</section>;
const Row = ({ gap = 8, align = 'center', children }) =>
  <div style={{ display: 'flex', alignItems: align, gap, flexWrap: 'wrap' }}>{children}</div>;
const Column = ({ children }) => <div style={{ display: 'flex', flexDirection: 'column', gap: 24 }}>{children}</div>;
const hidden = { position: 'absolute', width: 1, height: 1, overflow: 'hidden', clip: 'rect(0 0 0 0)', whiteSpace: 'nowrap' };

// Node positions on the 458 x 448 canvas: x, y, width. Ports sit 28 px below a card's top edge.
const NODE = { author: [16, 16], reviewer: [262, 16], you: [16, 172], skeptic: [262, 172], editor: [262, 318] };
const out = ([x, y]) => [x + 180, y + 28], into = ([x, y]) => [x, y + 28];
const at = ([x, y]) => ({ left: x, top: y, width: 180 });

function Gallery() {
  const [layout, setLayout] = useState('workbench');
  const [mode, setMode] = useState('delegation');
  const [show, setShow] = useState('all');
  const [tab, setTab] = useState('crew');
  const [notify, setNotify] = useState(true);
  const [web, setWeb] = useState(false);
  const [filter, setFilter] = useState('');
  const [message, setMessage] = useState('');
  const [motion, setMotion] = useState(true);
  const [log, setLog] = useState('');
  const [approvals, setApprovals] = useState(0);

  return <div className="rc" style={{ width: 1440, height: 900, overflow: 'hidden', padding: '28px 40px', background: 'var(--bg-app)', color: 'var(--text-primary)' }}>
    <h1 style={{ margin: 0, fontSize: 18, lineHeight: '28px', fontWeight: 600 }}>Components</h1>
    <p style={{ margin: '2px 0 0', fontSize: 13, color: 'var(--text-muted)' }}>Every v0.3 component in each state. The screens build from these.</p>
    <div role="status" data-testid="gallery-log" style={hidden}>{log}</div>
    <div data-testid="gallery-approvals" style={hidden}>{approvals}</div>
    <div style={{ display: 'grid', gridTemplateColumns: '440px 460px 380px', gap: 40, marginTop: 24, alignItems: 'start' }}>
      <Column>
        <Section title="Buttons">
          <Row><Button>Default</Button><Button variant="primary">Primary</Button><Button variant="ghost">Ghost</Button>
            <Button variant="primary" size={30}>Approve <Kbd onAccent>Ctrl ↵</Kbd></Button></Row>
          <Row gap={6}>{[26, 28, 30, 32, 34, 36].map(size => <Button key={size} size={size}>{size}</Button>)}</Row>
        </Section>
        <Section title="Chips and keys">
          <Row><Chip>Huddle</Chip><Chip tone="waiting" dot>Waiting for you</Chip><Chip tone="success" dot>Ready</Chip><Chip tone="accent">Local</Chip></Row>
          <Row><Count>2</Count><Count>12</Count><Kbd>Ctrl K</Kbd><Kbd>↵</Kbd></Row>
        </Section>
        <Section title="Segmented and tabs">
          <Row>
            <Segmented label="Layout" value={layout} onChange={setLayout} options={[{ value: 'workbench', label: 'Workbench' }, { value: 'native', label: 'Native' }]} />
            <Segmented label="Crew mode" size="md" value={mode} onChange={setMode} options={[{ value: 'delegation', label: 'Delegation' }, { value: 'huddle', label: 'Huddle' }]} />
            <Segmented label="Show" size="sm" value={show} onChange={setShow} options={[{ value: 'all', label: 'All' }, { value: 'you', label: 'To you' }]} />
          </Row>
          <div style={{ borderBottom: '1px solid var(--border-subtle)' }}>
            <Tabs label="Run views" value={tab} onChange={setTab} tabs={[{ id: 'crew', label: 'Crew' }, { id: 'changes', label: 'Changes', count: 2 },
              { id: 'plan', label: 'Plan', count: '2 of 4' }, { id: 'trace', label: 'Trace' }]} />
          </div>
        </Section>
        <Section title="Fields">
          <Row gap={16}>
            <SearchField label="Filter runs" placeholder="Filter runs" value={filter} onChange={setFilter} style={{ width: 216 }} />
            <Switch label="Notify me" checked={notify} onChange={setNotify} />
            <Switch label="Use the web" checked={web} onChange={setWeb} />
          </Row>
          <CommandSearch style={{ width: 400 }} />
        </Section>
        <Section title="Card, model strength and activity">
          <Row gap={24} align="flex-start">
            <Card style={{ width: 196, padding: '14px 16px' }}>
              <div style={{ fontSize: 12, color: 'var(--text-muted)' }}>Waiting for you</div>
              <div style={{ marginTop: 4, fontSize: 20, fontWeight: 600 }}>1</div>
            </Card>
            <div style={{ display: 'flex', flexDirection: 'column', gap: 10 }}>
              {[[1, 'gemma3:4b'], [2, 'qwen3:8b'], [3, 'claude-sonnet-5-5']].map(([level, name]) =>
                <span key={name} style={{ display: 'inline-flex', alignItems: 'center', gap: 8 }}>
                  <ModelStrength level={level} /><span className="rc-mono" style={{ fontSize: 12, color: 'var(--text-body)' }}>{name}</span>
                </span>)}
              <span style={{ display: 'inline-flex', alignItems: 'center', gap: 8, fontSize: 12, color: 'var(--text-muted)' }}>Waiting to review<TypingDots /></span>
            </div>
          </Row>
        </Section>
      </Column>

      <Column>
        <Section title="Agent tiles" gap={10}>
          {TILE_SIZES.map(size => <Row key={size} gap={10}>{['you', 'author', 'reviewer', 'skeptic', 'analyst', 'editor', 'agent'].map(role =>
            <AgentTile key={role} role={role} size={size} />)}</Row>)}
        </Section>
        <Section title="Node cards, connectors and canvas toolbar">
          <div className="rc-grid" style={{ position: 'relative', height: 448, borderRadius: 'var(--radius-xl)', border: '1px solid var(--border-subtle)', overflow: 'hidden' }}>
            <svg aria-hidden="true" width="458" height="448" style={{ position: 'absolute', left: 0, top: 0 }}>
              <Connector from={out(NODE.author)} to={into(NODE.reviewer)} tone="accent" flow={motion} />
              <Connector from={out(NODE.you)} to={into(NODE.skeptic)} tone="pending" />
            </svg>
            <EdgeLabel x={229} y={30} tone="accent">review</EdgeLabel>
            <EdgeLabel x={229} y={186}>next</EdgeLabel>
            <NodeCard role="author" name="patch-author" type="Lead" body="Writes the smallest fix." state="done" status="Sent the patch" tags={['qwen3:8b']} style={at(NODE.author)} />
            <NodeCard role="reviewer" name="patch-reviewer" type="Reviewer" state="working" status="Reviewing the patch" style={at(NODE.reviewer)} />
            <NodeCard role="you" name="You" type="Approver" state="waiting" status="1 approval waiting" style={at(NODE.you)} />
            <NodeCard role="skeptic" name="debate-skeptic" type="Challenger" state="idle" status="Reviews after the fix" style={at(NODE.skeptic)} />
            <NodeCard role="editor" name="brief-editor" type="Editor" body="Selected node" tags={['read only']} selected style={at(NODE.editor)} />
            <CanvasToolbar motion={motion} onToggleMotion={() => setMotion(!motion)} />
          </div>
        </Section>
      </Column>

      <Column>
        <Section title="Thought chain">
          <div><ThoughtChain steps={[
            { title: 'Plan agreed', state: 'done', items: ['debate-skeptic checked the plan'] },
            { title: 'Apply the fix', state: 'current', items: ['patch-author asked to edit a file'], badge: 'Waiting for you' },
            { title: 'Review by patch-reviewer', state: 'next' },
          ]} /></div>
        </Section>
        <Section title="Approval card">
          <ApprovalCard title="Edit src/Returns.cs" detail="patch-author · nothing is written until you approve" added={14} removed={3}
            lines={[{ kind: 'del', text: 'refunded += line.Quantity;' }, { kind: 'add', text: 'refunded += receipt.RefundedUnits;' }]}
            onApprove={() => { setLog('Approved'); setApprovals(n => n + 1); }} onReview={() => setLog('Review')} onReject={() => setLog('Rejected')} />
        </Section>
        <Section title="Composer">
          <Composer value={message} onChange={setMessage} mention="patch-author" model="qwen3:8b"
            onAttach={() => setLog('Attach')} onMention={() => setLog('Mention')} onModel={() => setLog('Model')}
            onSend={() => { setLog(`Sent: ${message.trim()}`); setMessage(''); }} />
        </Section>
      </Column>
    </div>
  </div>;
}

createRoot(document.getElementById('root')).render(<Gallery />);
