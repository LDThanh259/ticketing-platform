import type { ReactNode } from 'react';
import { Card } from '../card/Card';

export interface DataTableColumn<T> {
  key: string;
  header: ReactNode;
  render: (row: T) => ReactNode;
  align?: 'left' | 'center' | 'right';
  width?: string;
  /** Plain text label used in the stacked mobile representation. */
  mobileLabel?: string;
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
    <Card className="ui-data-table-card t-panel">
      {title || actions ? (
        <div className="ui-data-table-header t-panel-hd">
          <div>
            {title ? <h3 className="ui-data-table-title t-panel-t">{title}</h3> : null}
            {subtitle ? <span className="ui-data-table-subtitle t-panel-x">{subtitle}</span> : null}
          </div>
          {actions ? <div className="ui-data-table-actions t-panel-actions">{actions}</div> : null}
        </div>
      ) : null}
      {loading ? (
        <div className="ui-data-table-empty t-empty">{loadingText}</div>
      ) : rows.length === 0 ? (
        <div className="ui-data-table-empty t-empty">{emptyMessage}</div>
      ) : (
        <div
          className="ui-data-table-scroll t-tbl-wrap"
          tabIndex={0}
          role="region"
          aria-label={typeof title === 'string' ? title : 'Bảng dữ liệu'}
        >
          <table
            className="data-table t-tbl"
            aria-label={typeof title === 'string' ? title : undefined}
          >
            <thead>
              <tr>
                {columns.map((column) => (
                  <th
                    scope="col"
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
                    <td
                      key={column.key}
                      data-label={
                        column.mobileLabel ??
                        (typeof column.header === 'string' ? column.header : '')
                      }
                      style={{ textAlign: column.align ?? 'left' }}
                    >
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
