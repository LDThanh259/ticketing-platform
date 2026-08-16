import { Card } from '../../../../components/card/Card';
import { PieChart } from '../../../../components/charts/PieChart';
import { pieChartData, pieChartOptions } from '../../../../variables/charts';

const storage = [
  { label: 'Your files', value: '63%', percent: 63, color: '#4318FF' },
  { label: 'System', value: '25%', percent: 25, color: '#6AD2FF' },
  { label: 'Empty', value: '12%', percent: 12, color: '#EFF4FB' },
];

export function Storage() {
  return (
    <Card>
      <h3 className="card-heading">Storage</h3>
      <div className="chart-card-center">
        <PieChart
          data={pieChartData}
          labels={pieChartOptions.labels}
          colors={pieChartOptions.colors}
          size={170}
        />
      </div>
      <div className="storage-list">
        {storage.map((item) => (
          <div key={item.label} className="storage-row">
            <div style={{ display: 'flex', alignItems: 'center', gap: '0.5rem' }}>
              <i className="storage-dot" style={{ background: item.color }} />
              <span>{item.label}</span>
            </div>
            <div className="ui-progress">
              <span style={{ width: `${item.percent}%`, background: item.color }} />
            </div>
            <strong>{item.value}</strong>
          </div>
        ))}
      </div>
    </Card>
  );
}
