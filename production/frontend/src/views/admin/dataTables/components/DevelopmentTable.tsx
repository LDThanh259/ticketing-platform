import { DataTable } from '../../../../components/dataDisplay/DataTable';
import type { DataTableColumn } from '../../../../components/dataDisplay/DataTable';
import { tableDataDevelopment } from '../variables/columnsData';
import type { DevelopmentRow } from '../variables/columnsData';

export function DevelopmentTable() {
  const columns: DataTableColumn<DevelopmentRow>[] = [
    {
      key: 'name',
      header: 'NAME',
      render: (row) => (
        <div>
          <div style={{ fontWeight: 600 }}>{row.name}</div>
          <div style={{ fontSize: '0.8rem', color: 'var(--text-muted)' }}>{row.technology}</div>
        </div>
      ),
    },
    {
      key: 'technology',
      header: 'TECH',
      render: (row) => <span className="badge badge-active">{row.technology}</span>,
    },
    { key: 'date', header: 'DATE', render: (row) => row.date },
    {
      key: 'progress',
      header: 'PROGRESS',
      render: (row) => (
        <div className="ui-progress">
          <span style={{ width: `${Math.min(row.progress, 100)}%` }} />
        </div>
      ),
    },
  ];

  return (
    <DataTable
      title="Development Table"
      subtitle="Horizon UI PRO"
      columns={columns}
      rows={tableDataDevelopment}
      rowKey={(row) => row.name}
    />
  );
}
