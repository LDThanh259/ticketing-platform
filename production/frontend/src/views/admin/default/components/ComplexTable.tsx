import { DataTable } from '../../../../components/dataDisplay/DataTable';
import type { DataTableColumn } from '../../../../components/dataDisplay/DataTable';
import { TransparentMenu } from '../../../../components/menu/TransparentMenu';
import { tableDataComplex } from '../variables/columnsData';
import type { ComplexRow } from '../variables/columnsData';

export function ComplexTable() {
  const columns: DataTableColumn<ComplexRow>[] = [
    {
      key: 'name',
      header: 'NAME',
      render: (row) => <span style={{ fontWeight: 600 }}>{row.name}</span>,
    },
    {
      key: 'status',
      header: 'STATUS',
      render: (row) => {
        const className =
          row.status === 'Approved'
            ? 'badge badge-active'
            : row.status === 'Disable'
              ? 'badge badge-banned'
              : 'badge badge-locked';
        return <span className={className}>{row.status}</span>;
      },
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
    {
      key: 'actions',
      header: '',
      render: () => (
        <TransparentMenu
          ariaLabel="Row menu"
          items={[
            { label: 'View', icon: '👁️' },
            { label: 'Edit', icon: '✏️' },
            { label: 'Delete', icon: '🗑️', destructive: true },
          ]}
        />
      ),
    },
  ];

  return (
    <DataTable
      title="Complex Table"
      subtitle="Horizon UI PRO"
      columns={columns}
      rows={tableDataComplex}
      rowKey={(row) => row.name}
    />
  );
}
