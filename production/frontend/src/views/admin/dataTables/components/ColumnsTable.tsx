import { DataTable } from '../../../../components/dataDisplay/DataTable';
import type { DataTableColumn } from '../../../../components/dataDisplay/DataTable';
import { tableDataColumns } from '../variables/columnsData';
import type { ColumnsRow } from '../variables/columnsData';

export function ColumnsTable() {
  const columns: DataTableColumn<ColumnsRow>[] = [
    {
      key: 'name',
      header: 'NAME',
      render: (row) => <span style={{ fontWeight: 600 }}>{row.name}</span>,
    },
    {
      key: 'progress',
      header: 'PROGRESS',
      render: (row) => (
        <div className="ui-progress">
          <span style={{ width: `${Math.min(row.progress, 100)}%` }} />
        </div>
      ),
    },
    { key: 'quantity', header: 'QUANTITY', render: (row) => row.quantity.toLocaleString() },
    { key: 'date', header: 'DATE', render: (row) => row.date },
  ];

  return (
    <DataTable
      title="Columns Table"
      subtitle="Horizon UI PRO"
      columns={columns}
      rows={tableDataColumns}
      rowKey={(row) => row.name}
    />
  );
}
