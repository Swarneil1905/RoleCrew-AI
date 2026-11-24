// Adapted from Kibo UI's MIT table components (21st.dev Table by Hayden Bleasel).
// Source: https://github.com/haydenbleasel/kibo/blob/main/packages/table/index.tsx
// Retains the context/provider, header-group, row and flexRender cell composition.
// Uses native semantic elements and local pagination/filter state; omits sorting to preserve source order.
// Full upstream and TanStack licenses are included in NOTICE.txt and the bundled HTML.
import { createContext, useContext } from "react";
import { flexRender, useReactTable } from "@tanstack/react-table";

const TableContext = createContext(null);
export const useTable = () => useContext(TableContext);

export function TableProvider({ options, children }) {
  const table = useReactTable(options);
  return <TableContext.Provider value={table}>{children}</TableContext.Provider>;
}

export function TableHead({ header }) {
  return <th scope="col" colSpan={header.colSpan}>{header.isPlaceholder ? null : flexRender(header.column.columnDef.header, header.getContext())}</th>;
}

export function TableHeader() {
  const table = useTable();
  return <thead>{table.getHeaderGroups().map(group => <tr key={group.id}>{group.headers.map(header => <TableHead key={header.id} header={header}/>)}</tr>)}</thead>;
}

export function TableCell({ cell }) {
  return <td>{flexRender(cell.column.columnDef.cell, cell.getContext())}</td>;
}

export function TableRow({ row }) {
  return <tr>{row.getVisibleCells().map(cell => <TableCell key={cell.id} cell={cell}/>)}</tr>;
}

export function TableBody({ empty }) {
  const table = useTable();
  const rows = table.getRowModel().rows;
  return <tbody>{rows.length ? rows.map(row => <TableRow key={row.id} row={row}/>) : <tr><td className="table-empty" colSpan={table.getVisibleLeafColumns().length}>{empty}</td></tr>}</tbody>;
}
