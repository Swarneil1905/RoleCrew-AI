// v0.3 components (RD-03). One component per canvas pattern; screens build from these.
// Target: docs/design/mockups/v0.3/00-components. Styles: components.css (tokens only).
// The approval card, composer, thought chain and node canvas follow patterns from 21st.dev (MIT), rebuilt here;
// see THIRD_PARTY_NOTICES.md.
import React, { useId, useRef } from 'react';

const cx = (...names) => names.filter(Boolean).join(' ');

function Glyph({ size, width = 1.75, children }) {
  return <svg aria-hidden="true" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeLinecap="round" strokeLinejoin="round"
    width={size} height={size} strokeWidth={width}>{children}</svg>;
}

// RoleCrew's own role glyphs, drawn on a 24 px grid to sit with the Lucide set.
const ROLE_GLYPHS = {
  you: <><circle cx="12" cy="8" r="3.5" /><path d="M5 20c0-3.5 3.1-6 7-6s7 2.5 7 6" /></>,
  author: <><path d="M14 4h-8a2 2 0 0 0-2 2v12a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2v-8" /><path d="M18.4 2.6a2 2 0 0 1 2.9 2.9L12 14.8 8.5 15.5l.7-3.5z" /></>,
  reviewer: <><circle cx="11" cy="11" r="6.5" /><path d="m8.5 11 1.8 1.8 3.4-3.4M20 20l-4.2-4.2" /></>,
  skeptic: <><circle cx="12" cy="12" r="8.5" /><path d="M9.6 9.3a2.5 2.5 0 1 1 3.4 2.4c-.6.3-1 .8-1 1.5v.5M12 16.6h.01" /></>,
  analyst: <path d="M4 20V11M10 20V5M16 20v-6M3 20h18" />,
  editor: <path d="M5 6h14M5 11h14M5 16h9" />,
  agent: <><rect x="5" y="7" width="14" height="11" rx="3" /><path d="M12 3v4M9.5 12h.01M14.5 12h.01" /></>,
};
export const ROLES = Object.keys(ROLE_GLYPHS);
export const TILE_SIZES = [22, 26, 32, 36];

export function FileMark() {
  return <Glyph size={15}><path d="M14 3H7a2 2 0 0 0-2 2v14a2 2 0 0 0 2 2h10a2 2 0 0 0 2-2V8z" /><path d="M14 3v5h5" /></Glyph>;
}

export function Button({ variant = 'default', size = 34, className, children, ...props }) {
  return <button type="button" className={cx('rc-btn', variant !== 'default' && `rc-btn--${variant}`, className)}
    data-size={size === 34 ? undefined : size} {...props}>{children}</button>;
}

export function Kbd({ onAccent, hidden, children }) {
  return <span className={cx('rc-kbd', onAccent && 'rc-kbd--on-accent')} aria-hidden={hidden || undefined}>{children}</span>;
}

export function Chip({ tone = 'neutral', dot, children }) {
  return <span className={cx('rc-chip', tone !== 'neutral' && `rc-chip--${tone}`)}>{dot && <span className="rc-dot" />}{children}</span>;
}

export function Count({ children }) {
  return <span className="rc-count">{children}</span>;
}

// Left and right arrows (and Home, End) move between options and select them; both controls are horizontal.
function arrowSelect(event, options, index, choose, focusAt) {
  const step = { ArrowRight: 1, ArrowLeft: -1 }[event.key];
  if (!step && event.key !== 'Home' && event.key !== 'End') return;
  event.preventDefault();
  const next = event.key === 'Home' ? 0 : event.key === 'End' ? options.length - 1 : (index + step + options.length) % options.length;
  choose(options[next].value);
  focusAt(next);
}

export function Segmented({ label, options, value, onChange, size = 'lg' }) {
  const ref = useRef(null);
  const focusAt = index => ref.current?.querySelectorAll('button')[index]?.focus();
  return <div ref={ref} role="group" aria-label={label} className="rc-segmented" data-size={size === 'lg' ? undefined : size}>
    {options.map((option, index) => <button key={option.value} type="button" aria-pressed={option.value === value}
      onClick={() => onChange(option.value)} onKeyDown={event => arrowSelect(event, options, index, onChange, focusAt)}>{option.label}</button>)}
  </div>;
}

export function Tabs({ label, tabs, value, onChange }) {
  const ref = useRef(null);
  const id = useId();
  const focusAt = index => ref.current?.querySelectorAll('[role=tab]')[index]?.focus();
  const options = tabs.map(tab => ({ ...tab, value: tab.id }));
  return <div ref={ref} role="tablist" aria-label={label} className="rc-tabs">
    {tabs.map((tab, index) => <button key={tab.id} type="button" role="tab" id={tab.domId || `${id}-${tab.id}`} aria-selected={tab.id === value}
      aria-controls={tab.panel} aria-label={tab.ariaLabel} tabIndex={tab.id === value ? 0 : -1} onClick={() => onChange(tab.id)}
      onKeyDown={event => arrowSelect(event, options, index, onChange, focusAt)}>
      {tab.label}{tab.count != null && <span className="rc-tab-count">{tab.count}</span>}
    </button>)}
  </div>;
}

export function Switch({ label, checked, onChange, disabled, large }) {
  return <button type="button" role="switch" aria-label={label} aria-checked={checked} disabled={disabled} className={cx('rc-switch', large && 'rc-switch--large')}
    onClick={() => onChange(!checked)}><span /></button>;
}

export function SearchField({ label, placeholder, value, onChange, style, iconSize = 15 }) {
  return <label className="rc-field" style={style}>
    <Glyph size={iconSize}><circle cx="11" cy="11" r="7" /><path d="m20 20-3.5-3.5" /></Glyph>
    <input aria-label={label} placeholder={placeholder} value={value} onChange={event => onChange?.(event.target.value)} />
  </label>;
}

export function CommandSearch({ label = 'Search runs, crews and commands', shortcut = 'Ctrl K', onOpen, style }) {
  return <button type="button" className="rc-command" style={style} onClick={onOpen} aria-haspopup="dialog" aria-keyshortcuts="Control+K">
    <Glyph size={16}><circle cx="11" cy="11" r="7" /><path d="m20 20-3.5-3.5" /></Glyph>
    <span>{label}</span><Kbd>{shortcut}</Kbd>
  </button>;
}

export function Card({ className, children, ...props }) {
  return <div className={cx('rc-card', className)} {...props}>{children}</div>;
}

// Three bars: 1 light, 2 medium, 3 strong.
export function ModelStrength({ level, label }) {
  const decorative = label === '';
  return <span className="rc-bars" role={decorative ? undefined : 'img'} aria-hidden={decorative || undefined} aria-label={decorative ? undefined : label ?? `Strength ${level} of 3`}>
    {[1, 2, 3].map(bar => <i key={bar} className={bar <= level ? 'on' : undefined} />)}
  </span>;
}

export function TypingDots() {
  return <span className="rc-dots" aria-hidden="true"><i /><i /><i /></span>;
}

export function AgentTile({ role = 'agent', size = 32 }) {
  return <span className="rc-tile" data-role={role} data-size={size === 32 ? undefined : size}>
    <Glyph size={Math.round(size / 2)}>{ROLE_GLYPHS[role] ?? ROLE_GLYPHS.agent}</Glyph>
  </span>;
}

// Decorative: the status text next to it says what is happening.
export function CheckMark({ size = 14, width = 2.25 }) {
  return <Glyph size={size} width={width}><path d="m5 12 5 5 9-10" /></Glyph>;
}

export function FolderMark({ size = 14 }) {
  return <Glyph size={size}><path d="M3 7a2 2 0 0 1 2-2h4l2 2h8a2 2 0 0 1 2 2v8a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2z" /></Glyph>;
}

export function NextMark() {
  return <Glyph size={15} width={2.25}><path d="M5 12h14M13 6l6 6-6 6" /></Glyph>;
}

export function DownMark({ size = 14 }) {
  return <Glyph size={size} width={2}><path d="m6 9 6 6 6-6" /></Glyph>;
}

export function Spinner() {
  return <svg aria-hidden="true" width="12" height="12" viewBox="0 0 24 24" className="rc-spinner">
    <circle cx="12" cy="12" r="9" fill="none" strokeWidth="3" /><path d="M12 3a9 9 0 0 1 9 9" fill="none" strokeWidth="3" strokeLinecap="round" />
  </svg>;
}

// state: idle, working, waiting, done. selected adds the focus ring.
export function NodeCard({ role, name, type, body, status, state = 'idle', tags = [], selected, style, onSelect }) {
  const showBody = body || status || tags.length > 0;
  return <div className="rc-node" data-state={state} data-selected={selected ? '' : undefined} style={style}>
    {onSelect && <button type="button" className="rc-node-select" aria-label={'Inspect ' + name} aria-pressed={selected}
      title={name + ' · ' + body} onClick={onSelect} />}
    <span className="rc-port rc-port--in" /><span className="rc-port rc-port--out" />
    <div className="rc-node-head"><AgentTile role={role} /><div><div className="rc-node-name">{name}</div><div className="rc-type">{type}</div></div></div>
    {showBody && <div className="rc-node-body">
      {body && <div className="rc-node-text">{body}</div>}
      {status && <div className="rc-node-status">{state === 'working' ? <Spinner /> : <span className="rc-dot" />}{status}</div>}
      {tags.length > 0 && <div className="rc-node-tags">{tags.map(tag => <span key={tag} title={tag} className="rc-type rc-tag">{tag}</span>)}</div>}
    </div>}
  </div>;
}

export function PlaybackButton({ playing, disabled, onClick }) {
  return <Button size={30} disabled={disabled} onClick={onClick}>
    <Glyph size={13} width={2}>{playing ? <><rect x="6" y="5" width="4" height="14" rx="1" /><rect x="14" y="5" width="4" height="14" rx="1" /></>
      : <path d="M6 4l13 8-13 8Z" />}</Glyph>{playing ? 'Pause' : 'Play'}
  </Button>;
}

export function StepTrack({ steps, index }) {
  return <div className="rc-steps" role="group" aria-label="Test steps" tabIndex={0} aria-live="polite">{steps.map((label, i) =>
    <span key={i} title={label} data-complete={i < index || undefined} aria-current={i === index ? 'step' : undefined}>{label}</span>)}</div>;
}

export function ConnectorLayer({ width, height, edges }) {
  return <svg aria-hidden="true" width={width} height={height}>{edges.map((edge, i) =>
    <Connector key={i} from={edge.from} to={edge.to} route={edge.route} flow={edge.flow} tone={edge.tone} />)}</svg>;
}

// A curved wire between two points, for use inside an <svg>. tone: line, pending, waiting, accent.
export function Connector({ from, to, tone = 'line', flow, route }) {
  const [x1, y1] = from, [x2, y2] = to;
  const dx = Math.max(40, Math.abs(x2 - x1) * 0.5);
  const c1 = x2 > x1 ? x1 + dx : x1 - dx, c2 = x2 > x1 ? x2 - dx : x2 + dx;
  return <path d={route || `M${x1} ${y1} C${c1} ${y1}, ${c2} ${y2}, ${x2} ${y2}`} className={cx('rc-wire', tone !== 'line' && `rc-wire--${tone}`, flow && 'rc-wire--flow')} />;
}

export function EdgeLabel({ x, y, tone, children }) {
  return <span className="rc-type rc-edge-label" data-tone={tone} style={{ left: x, top: y }}>{children}</span>;
}

export function CanvasToolbar({ onZoomOut, onFit, onZoomIn, motion = true, onToggleMotion }) {
  return <div className="rc-canvas-tools" role="toolbar" aria-label="Canvas">
    <Button variant="ghost" aria-label="Zoom out" onClick={onZoomOut}>−</Button>
    <Button variant="ghost" onClick={onFit}>Fit</Button>
    <Button variant="ghost" aria-label="Zoom in" onClick={onZoomIn}>+</Button>
    <i aria-hidden="true" />
    <Button variant="ghost" aria-pressed={!motion} onClick={onToggleMotion}>{motion ? 'Pause motion' : 'Play motion'}</Button>
  </div>;
}

// steps: [{ title, state: 'done' | 'current' | 'next', items?: [], badge? }]
export function ThoughtChain({ steps, label = 'Plan' }) {
  return <ol aria-label={label} style={{ margin: 0, padding: 0, listStyle: 'none' }}>
    {steps.map((step, index) => <li key={step.id ?? step.title} className="rc-step" data-state={step.state}>
      {index < steps.length - 1 && <span className="rc-step-line" aria-hidden="true" />}
      <span className="rc-step-mark">{step.state === 'done' ? <span className="rc-step-done"><Glyph size={11} width={3}><path d="m5 12 5 5 9-10" /></Glyph></span>
        : step.state === 'current' ? <svg aria-hidden="true" width="18" height="18" viewBox="0 0 24 24" className="rc-step-current"><circle cx="12" cy="12" r="9" strokeWidth="2.25" strokeDasharray="4 3" /></svg>
          : <span className="rc-step-next" />}</span>
      <div className="rc-step-body">
        <div className="rc-step-title">{step.title}{step.badge && <span className="rc-step-badge">{step.badge}</span>}</div>
        {(step.items ?? []).map((item, i) => <div key={i} className="rc-step-item"><span>·</span><span>{item}</span></div>)}
      </div>
    </li>)}
  </ol>;
}

// The conversation (RD-05 part 3). The owner's words sit on the right; an agent's start with its tile, name and model · time.
export function OwnerMessage({ children }) {
  return <div className="rc-owner-msg">{children}</div>;
}

export function AgentMessage({ role, name, meta, children }) {
  return <div className="rc-agent-msg">
    <AgentTile role={role} size={26} />
    <div className="rc-agent-msg-body">
      <div className="rc-agent-msg-head"><span className="rc-agent-msg-name">{name}</span>{meta && <span className="rc-agent-msg-meta">{meta}</span>}</div>
      {children}
    </div>
  </div>;
}

// A one-line summary that opens to show its details, such as a turn's tool calls.
export function ExpandChip({ expanded, onClick, children }) {
  return <button type="button" className="rc-expand" aria-expanded={!!expanded} onClick={onClick}>
    <Glyph size={11} width={2}><path d="m9 6 6 6-6 6" /></Glyph>{children}
  </button>;
}

// Approve is the primary action; Ctrl+Enter anywhere in the card approves.
export function ApprovalCard({ role = 'author', title, detail, added, removed, lines = [], onApprove, onReview, onReject, busy, blocked }) {
  return <section aria-label="Approval needed" className="rc-approval"
    onKeyDown={event => { if (event.key !== 'Enter' || !(event.ctrlKey || event.metaKey) || event.repeat || event.shiftKey || event.altKey) return;
      event.preventDefault();
      if (!busy && !blocked && !event.nativeEvent.isComposing) onApprove?.(); }}>
    <div className="rc-approval-head">
      <AgentTile role={role} size={26} />
      <div><h3>{title}</h3><p>{detail}</p></div>
      {added != null && <span className="rc-mono rc-approval-add">+{added}</span>}
      {removed != null && <span className="rc-mono rc-approval-del">−{removed}</span>}
    </div>
    {lines.length > 0 && <div className="rc-mono rc-diff">{lines.map((line, index) =>
      <div key={index} className={line.kind === 'add' ? 'rc-diff-add' : 'rc-diff-del'}>{line.kind === 'add' ? '+' : '−'} {line.text}</div>)}</div>}
    <div className="rc-approval-actions">
      <Button variant="primary" size={30} data-approve disabled={busy || blocked} onClick={onApprove} aria-keyshortcuts="Control+Enter">
        Approve <Kbd onAccent hidden>Ctrl ↵</Kbd></Button>
      <Button size={30} data-changes onClick={onReview}>Review changes</Button>
      <i aria-hidden="true" />
      <Button variant="ghost" size={30} data-reject disabled={busy} aria-keyshortcuts="Control+Shift+Backspace" onClick={onReject}>Reject</Button>
    </div>
  </section>;
}

// Enter sends, Shift+Enter adds a line. Send is off while the message is empty.
// Attach, the @mention chip and the model chip appear only when their handler is given (no unwired controls).
export function Composer({ value, onChange, onSend, onAttach, mention, onMention, model, modelLevel = 2, onModel, busy, children,
  placeholder = 'Message the crew, or @mention one agent' }) {
  const empty = busy || !value?.trim();
  return <div className="rc-composer">
    <textarea aria-label="Message the crew" readOnly={busy} placeholder={placeholder} rows={1} value={value} onChange={event => onChange?.(event.target.value)}
      onKeyDown={event => { if (event.key !== 'Enter' || event.shiftKey || event.nativeEvent.isComposing) return; event.preventDefault(); if (!empty) onSend?.(); }} />
    <div className="rc-composer-bar">
      {children}
      {onAttach && <Button variant="ghost" className="rc-icon-btn" aria-label="Attach files" onClick={onAttach}>
        <Glyph size={15}><path d="m21 11-8.5 8.5a5 5 0 0 1-7-7L14 4a3.5 3.5 0 0 1 5 5l-8.5 8.5a2 2 0 0 1-3-3L15 7" /></Glyph>
      </Button>}
      {mention && onMention && <Button variant="ghost" className="rc-chip-btn rc-mention" aria-label={`Talking to ${mention}. Change who`} onClick={onMention}>@{mention}</Button>}
      {model && onModel && <Button variant="ghost" className="rc-chip-btn" aria-label={`Model ${model}. Change model`} onClick={onModel}><ModelStrength level={modelLevel} label="" />{model}</Button>}
      <i aria-hidden="true" />
      <Kbd hidden>↵</Kbd>
      <button type="button" className="rc-send" aria-label="Send" disabled={empty} onClick={onSend}>
        <Glyph size={14} width={2.25}><path d="M12 19V5M5 12l7-7 7 7" /></Glyph>
      </button>
    </div>
  </div>;
}
