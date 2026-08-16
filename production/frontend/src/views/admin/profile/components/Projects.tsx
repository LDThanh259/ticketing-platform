import { DataTable } from '../../../../components/dataDisplay/DataTable';
import type { DataTableColumn } from '../../../../components/dataDisplay/DataTable';

interface ProjectRow {
  name: string;
  status: string;
  date: string;
  progress: number;
}

const projects: ProjectRow[] = [
  { name: 'Horizon UI', status: 'Active', date: '18 Apr 2022', progress: 75.5 },
  { name: 'Ticketing Platform', status: 'Active', date: '20 May 2021', progress: 90 },
  { name: 'NFT Marketplace', status: 'Archived', date: '12 Jul 2021', progress: 50.5 },
  { name: 'Seating Map', status: 'Active', date: '24 Oct 2022', progress: 35.2 },
];

export function Projects() {
  const columns: DataTableColumn<ProjectRow>[] = [
    {
      key: 'name',
      header: 'NAME',
      render: (row) => <span style={{ fontWeight: 600 }}>{row.name}</span>,
    },
    {
      key: 'status',
      header: 'STATUS',
      render: (row) => <span className="badge badge-active">{row.status}</span>,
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
      title="Projects"
      subtitle="All projects"
      columns={columns}
      rows={projects}
      rowKey={(row) => row.name}
    />
  );
}
