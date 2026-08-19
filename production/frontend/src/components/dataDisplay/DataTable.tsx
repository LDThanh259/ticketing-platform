import type { ReactNode } from 'react';
import { Card } from '../card/Card';

export interface DataTableColumn<T> {
  key: string;
  header: ReactNode;
  render: (row: T) => ReactNode;
  align?: 'left' | 'center' | 'right';
  width?: string;
}

export interface DataTableProps<T> {
  title?: ReactNode;
  subtitle?: string;
  actions?: ReactNode;
  columns: DataTableColumn<T>[];
  rows: T[];
  rowKey: (row: T) => string;
  loading?: boolean;
  loadingText?: string;
  emptyMessage?: string;
  onRowClick?: (row: T) => void;
}

export function DataTable<T>({
  title,
  subtitle,
  actions,
  columns,
  rows,
  rowKey,
  loading = false,
  loadingText = 'Loading...',
  emptyMessage = 'No records found',
  onRowClick,
}: DataTableProps<T>) {
  return (
    <Card className="ui-data-table-card">
      {title || actions ? (
        <div className="ui-data-table-header">
          <div>
            {title ? <h3 className="ui-data-table-title">{title}</h3> : null}
            {subtitle ? <span className="ui-data-table-subtitle">{subtitle}</span> : null}
          </div>
          {actions ? <div className="ui-data-table-actions">{actions}</div> : null}
        </div>
      ) : null}
      {loading ? (
        <div className="ui-data-table-empty">{loadingText}</div>
      ) : rows.length === 0 ? (
        <div className="ui-data-table-empty">{emptyMessage}</div>
      ) : (
        <div className="ui-data-table-scroll">
          <table className="data-table">
            <thead>
              <tr>
                {columns.map((column) => (
                  <th
                    key={column.key}
                    style={{ width: column.width, textAlign: column.align ?? 'left' }}
                  >
                    {column.header}
                  </th>
                ))}
              </tr>
            </thead>
            <tbody>
              {rows.map((row) => (
                <tr key={rowKey(row)} onClick={onRowClick ? () => onRowClick(row) : undefined}>
                  {columns.map((column) => (
                    <td key={column.key} style={{ textAlign: column.align ?? 'left' }}>
                      {column.render(row)}
                    </td>
                  ))}
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </Card>
  );
}
