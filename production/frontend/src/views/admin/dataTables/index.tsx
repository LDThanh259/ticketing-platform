import { DevelopmentTable } from './components/DevelopmentTable';
import { CheckTable } from './components/CheckTable';
import { ColumnsTable } from './components/ColumnsTable';
import { ComplexTable } from './components/ComplexTable';

export default function DataTables() {
  return (
    <div className="view-page">
      <div className="view-grid-2">
        <DevelopmentTable />
        <CheckTable />
      </div>
      <div className="view-grid-2">
        <ColumnsTable />
        <ComplexTable />
      </div>
    </div>
  );
}
