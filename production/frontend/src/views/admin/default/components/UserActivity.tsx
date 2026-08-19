import { Card } from '../../../../components/card/Card';
import { BarChart } from '../../../../components/charts/BarChart';
import {
  barChartDataUserActivity,
  barChartOptionsUserActivity,
} from '../../../../variables/charts';

export function UserActivity() {
  return (
    <Card className="chart-card">
      <div className="chart-card-header">
        <strong className="chart-card-title">User Activity</strong>
        <select className="chart-select" defaultValue="Weekly">
          <option value="Weekly">Weekly</option>
          <option value="Daily">Daily</option>
          <option value="Monthly">Monthly</option>
        </select>
      </div>
      <div className="chart-card-body">
        <BarChart
          chartData={barChartDataUserActivity}
          chartOptions={barChartOptionsUserActivity}
          height={240}
        />
      </div>
    </Card>
  );
}
