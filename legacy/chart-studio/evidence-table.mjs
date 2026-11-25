import { getCoreRowModel, getFilteredRowModel, getPaginationRowModel } from "@tanstack/table-core";

export const evidencePageSize = 16;
export function evidenceColumns(group, measure, label, isRowChart) {
  return [
    { accessorKey: "cell", header: "Cell", cell: info => info.getValue() },
    ...(!isRowChart ? [{ id: "group", accessorFn: () => label, header: group, cell: info => info.getValue(), enableGlobalFilter: false }] : []),
    { accessorKey: "amount", header: measure, cell: info => info.getValue() },
  ];
}

export function evidenceOptions(data, columns, query, pagination, onPaginationChange) {
  return {
    data, columns,
    state: { globalFilter: query.trim(), pagination },
    onPaginationChange,
    globalFilterFn: "includesString",
    getCoreRowModel: getCoreRowModel(),
    getFilteredRowModel: getFilteredRowModel(),
    getPaginationRowModel: getPaginationRowModel(),
    getRowId: (_, index) => String(index),
    enableSorting: false,
    autoResetPageIndex: false,
  };
}
