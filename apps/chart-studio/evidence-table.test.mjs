import { test } from "node:test";
import assert from "node:assert/strict";
import { createTable } from "@tanstack/table-core";
import { evidenceColumns, evidenceOptions, evidencePageSize } from "./evidence-table.mjs";

function tableFor(rows, query = "", pageIndex = 0, isRowChart = false) {
  const options = evidenceOptions(rows, evidenceColumns("Region", "Sales", "West", isRowChart), query, { pageIndex, pageSize: evidencePageSize }, () => {});
  const table = createTable(options);
  table.setOptions(previous => ({ ...previous, state: { ...table.initialState, ...options.state } }));
  return table;
}

test("search finds a full workbook address on a later source page without changing order or precision", () => {
  const rows = Array.from({length: 48}, (_, i) => ({cell:`Sheet1!J${i+100}`,amount:i===26?'9007199254740993.12500':String(i)}));
  const table = tableFor(rows, " sheet1!j126 ");
  assert.equal(table.getFilteredRowModel().rows.length, 1);
  assert.deepEqual(table.getRowModel().rows[0].original, {cell:"Sheet1!J126",amount:"9007199254740993.12500"});
  assert.equal(table.getRowModel().rows[0].getValue("amount"), "9007199254740993.12500");
  assert.deepEqual(tableFor(rows,"",1).getRowModel().rows.map(r=>r.original.cell), rows.slice(16,32).map(r=>r.cell));
});

test("search uses exact amount text and addresses, not the repeated group label", () => {
  const rows = [{cell:"B2",amount:"120"},{cell:"B3",amount:"-18.50"},{cell:"B4",amount:"43.25"}];
  assert.deepEqual(tableFor(rows,"-18.50").getRowModel().rows.map(r=>r.original.cell), ["B3"]);
  assert.equal(tableFor(rows,"West").getFilteredRowModel().rows.length, 0);
  assert.equal(tableFor(rows,"missing").getRowModel().rows.length, 0);
  assert.deepEqual(tableFor(rows).getRowModel().rows.map(r=>r.original), rows);
  assert.equal(tableFor(rows,"",0,true).getAllColumns().length, 2);
});

test("empty and changed selections contain only their own source cells", () => {
  assert.equal(tableFor([]).getRowModel().rows.length, 0);
  const second = tableFor([{cell:"Other!J126",amount:"-0.0000001"}],"Sheet1!J126");
  assert.equal(second.getFilteredRowModel().rows.length,0);
});
