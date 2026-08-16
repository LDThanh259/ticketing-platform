import { Card } from '../../../../components/card/Card';
import { BarChart } from '../../../../components/charts/BarChart';
import {
  barChartDataDailyTraffic,
  barChartOptionsDailyTraffic,
} from '../../../../variables/charts';

export function DailyTraffic() {
  return (
    <Card className="chart-card">
      <div className="chart-card-header">
        <div>
          <span className="mini-stat-label">Daily Traffic</span>
          <strong className="chart-card-value">2.579</strong>
        </div>
        <select className="chart-select" defaultValue="Daily">
          <option value="Daily">Daily</option>
          <option value="Weekly">Weekly</option>
          <option value="Monthly">Monthly</option>
        </select>
      </div>
      <div className="chart-card-body">
        <BarChart
          chartData={barChartDataDailyTraffic}
          chartOptions={barChartOptionsDailyTraffic}
          height={240}
        />
      </div>
    </Card>
  );
}
