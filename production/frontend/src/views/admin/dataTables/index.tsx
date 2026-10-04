import { DevelopmentTable } from './components/DevelopmentTable';
import { CheckTable } from './components/CheckTable';
import { ColumnsTable } from './components/ColumnsTable';
import { ComplexTable } from './components/ComplexTable';

export default function DataTables() {
  return (
    <section className="t-stack view-page" aria-labelledby="data-tables-title">
      <div className="page-header">
        <div>
          <h2 id="data-tables-title" className="page-title">
            Bảng dữ liệu
          </h2>
          <p className="page-subtitle">Bảng mẫu dùng chung bố cục và trạng thái của admin.</p>
        </div>
      </div>
      <div className="view-grid-2">
        <DevelopmentTable />
        <CheckTable />
      </div>
      <div className="view-grid-2">
        <ColumnsTable />
        <ComplexTable />
      </div>
    </section>
  );
}
