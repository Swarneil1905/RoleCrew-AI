import React, { useLayoutEffect, useRef, useState } from 'react';
import { CanvasToolbar, ConnectorLayer, EdgeLabel, NodeCard } from '../../design/components.jsx';
import { fitView, zoomBy } from './crew-model.mjs';
import { geometry } from './board-model.mjs';

export function CrewGraph({ owner, nodes, selected, select, replay, paused }) {
  const [motion, setMotion] = useState(true);
  const [zoom, setZoom] = useState(null);
  const [fit, setFit] = useState(1);
  const viewport = useRef(null);
  const { cards, height } = geometry(nodes.length - 1);
  useLayoutEffect(() => {
    const observer = new ResizeObserver(([entry]) => {
      const { width, height: available } = entry.contentRect;
      if (width && available) setFit(fitView({ width: 812, height }, entry.contentRect).scale);
    });
    observer.observe(viewport.current);
    return () => observer.disconnect();
  }, [height]);
  const scale = zoom ?? fit;
  const lead = cards[1].top + 28;
  const edges = nodes.map(({ name, label }, i) => {
    const y = cards[i + 1].top + 28;
    const active = name === replay.current;
    const edge = i ? { from: [506, lead], to: [598, y], x: 554, y: y + Math.max(-56, Math.min(52, (lead - y) / 2)), label }
      : { from: [196, lead + 30], to: [290, lead], x: 244, y: lead + 16, label: owner.label };
    return { ...edge, tone: active ? 'accent' : undefined, flow: active };
  });
  return <div className="crew-graph rc-grid" data-paused={!motion || paused}>
    <div ref={viewport} className="board-viewport">
      <div className="crew-drawing" style={{ height, zoom: scale }}>
        <ConnectorLayer width={812} height={height} edges={edges} />
        {edges.map(({ x, y, label, tone }, i) => <EdgeLabel key={i} x={x} y={y} tone={tone}>{label}</EdgeLabel>)}
        <NodeCard role={owner.role} name={owner.name} type={owner.type} body={owner.body} style={cards[0]} />
        {nodes.map(({ name, type, role, body, tags }, i) => {
          const ready = replay.ready.includes(name);
          return <NodeCard key={name} role={role} name={name} type={type} style={cards[i + 1]} tags={tags} body={body}
            state={name === replay.current ? 'ready' : ready ? 'done' : 'idle'} status={ready && 'Ready'}
            selected={name === selected} onSelect={() => select(name)} />;
        })}
      </div>
    </div>
    <CanvasToolbar motion={motion} onToggleMotion={() => setMotion(!motion)} onZoomOut={() => setZoom(Math.max(Math.min(fit, 0.5), scale - 0.1))}
      onZoomIn={() => setZoom(zoomBy(scale, 1))} onFit={() => { setZoom(null); viewport.current.scrollTo(0, 0); }} />
  </div>;
}
