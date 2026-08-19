import { DataTable } from '../../../../components/dataDisplay/DataTable';
import type { DataTableColumn } from '../../../../components/dataDisplay/DataTable';
import { tableDataTopCreators } from '../variables/columnsData';
import type { TopCreatorRow } from '../variables/columnsData';

export function TableTopCreators() {
  const columns: DataTableColumn<TopCreatorRow>[] = [
    {
      key: 'name',
      header: 'NAME',
      render: (row) => (
        <div style={{ display: 'flex', alignItems: 'center', gap: '0.75rem' }}>
          <img className="ui-creator-avatar" src={row.avatar} alt={row.name} />
          <span style={{ fontWeight: 600 }}>{row.name}</span>
        </div>
      ),
    },
    {
      key: 'type',
      header: 'TYPE',
      render: (row) => <span className="badge badge-active">{row.type}</span>,
    },
    {
      key: 'value',
      header: 'VALUE',
      render: (row) => (
        <span style={{ fontWeight: 700, color: '#34d399' }}>${row.value.toLocaleString()}</span>
      ),
    },
  ];

  return (
    <DataTable
      title="Top Creators"
      subtitle="Horizon UI PRO"
      columns={columns}
      rows={tableDataTopCreators}
      rowKey={(row) => row.name}
    />
  );
}
