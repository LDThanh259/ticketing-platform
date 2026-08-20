import { Card } from '../../../../components/card/Card';
import { IconBox } from '../../../../components/icons/IconBox';
import { LineChart } from '../../../../components/charts/LineChart';
import { HSeparator } from '../../../../components/separator/Separator';
import { lineChartDataTotalSpent, lineChartOptionsTotalSpent } from '../../../../variables/charts';

export function TotalSpent() {
  return (
    <Card className="chart-card">
      <div className="chart-card-header">
        <div>
          <span className="mini-stat-label">Total Spent</span>
          <strong className="chart-card-value">$7,525</strong>
        </div>
        <IconBox>💳</IconBox>
      </div>
      <div className="chart-card-metrics">
        <span className="chart-metric">
          <i style={{ background: 'var(--tbx-accent)' }} />
          Revenue
        </span>
        <span className="chart-metric">
          <i style={{ background: 'var(--tbx-info)' }} />
          Profit
        </span>
      </div>
      <div className="chart-card-body">
        <LineChart
          chartData={lineChartDataTotalSpent}
          chartOptions={lineChartOptionsTotalSpent}
          height={220}
        />
      </div>
      <HSeparator style={{ margin: '1rem 0' }} />
      <div className="chart-card-footer">
        <span>Total Sales</span>
        <strong>$7,525</strong>
      </div>
    </Card>
  );
}
