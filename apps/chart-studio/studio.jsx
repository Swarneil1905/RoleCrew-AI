import { useEffect, useRef, useState } from "react";
import { createRoot } from "react-dom/client";
import { SegmentedControl, SegmentedControlItem } from "@astryxdesign/core/SegmentedControl";
import "@astryxdesign/core/astryx.css";
import "./studio.css";
import { Status } from "./Status";
import { EvidenceTable } from "./EvidenceTable";
import { chartRange, displayValue } from "./chart-math.mjs";

const tickFormat = new Intl.NumberFormat(undefined, { notation: "compact", maximumFractionDigits: 1 });
const tick = value => value !== 0 && (Math.abs(value) < .01 || Math.abs(value) >= 1e15) ? value.toExponential(2) : tickFormat.format(value);
const pageSize = 16;

function Plot({ points, range, total, mode, selected, onSelect, offset }) {
  const [hover, setHover] = useState(null);
  const width = 790, height = 320, left = 78, right = width - 24, top = 26, bottom = height - 38;
  const { magnitude: maxAbs, low, high, ticks } = range;
  const values = points.map(p => p.value / maxAbs);
  const y = v => bottom - (v-low) / (high-low || 1) * (bottom-top);
  const step = (right-left)/points.length, x = i => left+(i+0.5)*step;
  const focused = hover !== null && hover < points.length ? hover : selected-offset;
  const line = values.map((v,i) => (i ? "L" : "M") + x(i)+" "+y(v)).join(" ");
  function move(e,i) {
    const keys = { ArrowRight: offset+i+1, ArrowDown: offset+i+1, ArrowLeft: offset+i-1, ArrowUp: offset+i-1, Home: 0, End: total-1 };
    if (e.key === "Enter" || e.key === " ") { e.preventDefault(); onSelect(i+offset); return; }
    if (!(e.key in keys)) return;
    e.preventDefault();
    const n = Math.max(0, Math.min(total-1,keys[e.key]));
    onSelect(n,true);
  }
  return <div className="plot-wrap"><svg viewBox={'0 0 '+width+' '+height} aria-label="Interactive chart. Use the arrow keys to select a point." role="group" onMouseLeave={()=>setHover(null)}>
    {ticks.map((v,i)=><g key={i}><line className="guide" x1={left} x2={right} y1={y(v)} y2={y(v)}/><text className="axis" x={left-12} y={y(v)+4} textAnchor="end">{tick(v*maxAbs)}</text></g>)}
    <line className="zero" x1={left} x2={right} y1={y(0)} y2={y(0)}/>
    {mode==="line" && <><path d={line+" L"+x(points.length-1)+" "+y(0)+" L"+x(0)+" "+y(0)+" Z"} fill="url(#shade)"/><path d={line} className="series"/></>}
    <defs><linearGradient id="shade" x1="0" y1="0" x2="0" y2="1"><stop stopColor="#a99aff" stopOpacity=".29"/><stop offset="1" stopColor="#a99aff" stopOpacity=".025"/></linearGradient></defs>
    {points.map((p,i)=><g key={offset+i} data-point={offset+i} role="button" tabIndex={i+offset===selected?0:-1} aria-label={p.label+' '+p.exact} aria-pressed={i+offset===selected} onMouseEnter={()=>setHover(i)} onFocus={()=>setHover(i)} onBlur={()=>setHover(null)} onKeyDown={e=>move(e,i)} onClick={()=>onSelect(i+offset)}>
      <rect x={x(i)-step/2} y={top} width={step} height={bottom-top+26} fill="transparent"/><title>{p.label} · {p.exact}</title>
      {i===focused && <line className="cursor-line" x1={x(i)} x2={x(i)} y1={top} y2={bottom}/>}
      {mode==="bar"?<rect className={'data-mark '+(i===focused?'highlight':'')} x={x(i)-Math.min(46,step*.62)/2} y={Math.min(y(0),y(values[i]))} width={Math.min(46,step*.62)} height={Math.max(1,Math.abs(y(values[i])-y(0)))} rx="3"/>:<circle className={'data-mark '+(i===focused?'highlight':'')} cx={x(i)} cy={y(values[i])} r={i===focused?7:4.5} strokeWidth="2"/>}
      <text x={x(i)} y={bottom+22} textAnchor="middle" className="axis">{p.label.length>Math.max(5,step/8)?p.label.slice(0,Math.max(4,Math.floor(step/8)-1))+"…":p.label}</text>
    </g>)}
  </svg><p className="hover-value">{points[focused] ? points[focused].label+" · "+points[focused].exact : "Select a point for details"}</p></div>;
}

function Studio({ data }) {
  const [mode,setMode] = useState(data.kind);
  const [selected,setSelected] = useState(Math.max(0,Math.min(data.points.length-1,data.selected)));
  const keyboardFocus = useRef(false);
  const chartRef = useRef(null);
  const range = chartRange(data.points);
  useEffect(()=>{if(keyboardFocus.current) { chartRef.current?.querySelector('[data-point="'+selected+'"]')?.focus(); keyboardFocus.current=false; }},[selected]);
  const offset=Math.floor(selected/pageSize)*pageSize;
  const point=data.points[selected], rows=point.rows || [];
  const fromSheet = data.source === "sheet";
  const choose=(i,focus=false)=>{keyboardFocus.current=focus; setSelected(i)};
  return <main><header><div className="brand"><span className="mark" aria-hidden="true">⌁</span>RoleCrew AI <span className="slash">/</span> Chart studio</div><Status source={data.source}>{data.source==="sheet"?"Spreadsheet":"Model output"}</Status></header>
    <section className="heading"><div><p className="context">{data.context}</p><h1>{data.title}</h1></div></section>
    <div className="workspace"><section className="chart-card" ref={chartRef}><div className="chart-head"><h2>{fromSheet ? data.measure : "Agent series"}</h2><SegmentedControl value={mode} onChange={setMode} label="Chart type" size="sm" className="mode"><SegmentedControlItem value="line" label="Line"/><SegmentedControlItem value="bar" label="Bars"/></SegmentedControl></div>
      <p className="axis-note">{data.order} {mode==='line' && (data.source==='sheet'?'Lines connect the categories in the displayed order.':'Line spacing follows the supplied point order.')} {data.points.length > pageSize && 'All pages share one value scale.'}</p><Plot key={offset} points={data.points.slice(offset,offset+pageSize)} range={range} total={data.points.length} mode={mode} selected={selected} offset={offset} onSelect={choose}/>
      {data.points.length>pageSize&&<nav aria-label="Chart pages"><button disabled={!offset} onClick={()=>choose(offset-pageSize)}>Previous</button><span>{offset+1}–{Math.min(offset+pageSize,data.points.length)} of {data.points.length}</span><button disabled={offset+pageSize>=data.points.length} onClick={()=>choose(offset+pageSize)}>Next</button></nav>}
    </section><aside><p className="context">Selected {data.group}</p><h2>{point.label}</h2><strong className="amount">{displayValue(point)}</strong><p className="exact">{fromSheet ? "Source value" : "Value reported by the model"} <b>{point.exact}</b></p>{displayValue(point).startsWith('≈') && <p className="axis-note">≈ marks a rounded display value.</p>}{data.unit && <p>{data.unit}</p>}
    {data.source==="sheet"?<><hr/><div className="source-count">{rows.length} contributing {rows.length===1?"row":"rows"}</div><p>{data.sheet}</p></>:<p>Check these figures against the original request or spreadsheet before accepting them.</p>}</aside></div>
    {data.source==="sheet" && <EvidenceTable key={selected} rows={rows} label={point.label} group={data.group} measure={data.measure} isRowChart={data.isRowChart} sheet={data.sheet}/>}
  </main>;
}

function App(){
  const [data,setData]=useState(null);
  useEffect(()=>{
    const bridge=window.chrome?.webview;
    if(!bridge) return;
    const receive=e=>{ if(e.data?.points?.length) setData(e.data); };
    bridge.addEventListener("message",receive);
    bridge.postMessage("ready");
    return ()=>bridge.removeEventListener("message",receive);
  },[]);
  return data?<Studio data={data}/>:<p className="loading">Opening chart…</p>;
}
createRoot(document.getElementById("root")).render(<App/>);
