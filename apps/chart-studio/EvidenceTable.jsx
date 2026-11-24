import { useId, useMemo, useRef, useState } from "react";
import { TableProvider, TableHeader, TableBody, useTable } from "./KiboTable";
import { evidenceColumns, evidenceOptions, evidencePageSize } from "./evidence-table.mjs";

function EvidenceRows({ id, label, query, total }) {
  const table = useTable();
  const count = table.getFilteredRowModel().rows.length;
  const { pageIndex, pageSize } = table.getState().pagination;
  const start = pageIndex * pageSize;
  return <>
    <p className="table-count" role="status" aria-live="polite">{count === total ? `${count} source ${count === 1 ? "row" : "rows"}` : `${count} of ${total} source rows match`} · source order</p>
    <div className="table-scroll"><table id={id} aria-label={'Source rows for '+label}>
      <TableHeader/><TableBody empty={query.trim() ? `No source rows match “${query.trim()}”. Clear the search to see all rows.` : "No source rows for this selection."}/>
    </table></div>
    {total > evidencePageSize && <nav aria-label="Source table pages">
      <button disabled={!table.getCanPreviousPage()} onClick={()=>table.previousPage()}>Previous rows</button>
      <span>{count ? start+1 : 0}–{Math.min(start+pageSize,count)} of {count}</span>
      <button disabled={!table.getCanNextPage()} onClick={()=>table.nextPage()}>Next rows</button>
    </nav>}
  </>;
}

export function EvidenceTable({ rows, label, group, measure, isRowChart, sheet }) {
  const [query, setQuery] = useState("");
  const [pagination, setPagination] = useState({ pageIndex: 0, pageSize: evidencePageSize });
  const input = useRef(null);
  const id = useId();
  const columns = useMemo(()=>evidenceColumns(group, measure, label, isRowChart), [group, measure, label, isRowChart]);
  const updateQuery = value => { setQuery(value); setPagination(p=>({...p,pageIndex:0})); };
  const clear = () => { updateQuery(""); input.current?.focus(); };
  return <section className="evidence">
    <div className="chart-head"><h2>Source rows</h2><span>{sheet} · {label}</span></div>
    <div className="table-search">
      <label htmlFor={id+'-search'}>Find a source row</label>
      <div className="table-search-controls"><input ref={input} id={id+'-search'} type="search" value={query} placeholder="Cell address or exact amount" aria-controls={id} onChange={e=>updateQuery(e.target.value)} onKeyDown={e=>{if(e.key==='Escape'){e.preventDefault();clear();}}}/>
      <button disabled={!query} onClick={clear}>Clear</button></div>
    </div>
    <TableProvider options={evidenceOptions(rows, columns, query, pagination, setPagination)}>
      <EvidenceRows id={id} label={label} query={query} total={rows.length}/>
    </TableProvider>
  </section>;
}
