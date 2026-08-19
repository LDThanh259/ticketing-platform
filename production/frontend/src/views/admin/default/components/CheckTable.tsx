import { useState } from 'react';
import { DataTable } from '../../../../components/dataDisplay/DataTable';
import type { DataTableColumn } from '../../../../components/dataDisplay/DataTable';
import { SwitchField } from '../../../../components/fields/SwitchField';
import { tableDataCheck } from '../variables/columnsData';
import type { CheckRow } from '../variables/columnsData';

export function CheckTable() {
  const [checked, setChecked] = useState<Record<string, boolean>>({});

  const columns: DataTableColumn<CheckRow>[] = [
    {
      key: 'name',
      header: 'NAME',
      render: (row) => (
        <div style={{ display: 'flex', alignItems: 'center', gap: '0.75rem' }}>
          <SwitchField
            id={`check-${row.name}`}
            label={row.name}
            checked={checked[row.name] ?? row.checked}
            onChange={(value) => setChecked((current) => ({ ...current, [row.name]: value }))}
          />
        </div>
      ),
    },
    {
      key: 'progress',
      header: 'PROGRESS',
      render: (row) => (
        <div className="ui-progress">
          <span style={{ width: `${Math.min(row.progress * 4, 100)}%` }} />
        </div>
      ),
    },
    { key: 'quantity', header: 'QUANTITY', render: (row) => row.quantity.toLocaleString() },
    { key: 'date', header: 'DATE', render: (row) => row.date },
  ];

  return (
    <DataTable
      title="Check Table"
      subtitle="Horizon UI PRO"
      columns={columns}
      rows={tableDataCheck}
      rowKey={(row) => row.name}
    />
  );
}
