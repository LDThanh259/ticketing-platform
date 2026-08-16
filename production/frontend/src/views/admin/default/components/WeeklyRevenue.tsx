import { Card } from '../../../../components/card/Card';
import { BarChart } from '../../../../components/charts/BarChart';
import { lineChartOptionsTotalSpent } from '../../../../variables/charts';
import { barChartDataWeeklyRevenue } from '../../../../variables/charts';

export function WeeklyRevenue() {
  return (
    <Card className="chart-card">
      <div className="chart-card-header">
        <div>
          <span className="mini-stat-label">Weekly Revenue</span>
          <strong className="chart-card-value">$7,966</strong>
        </div>
      </div>
      <div className="chart-card-body">
        <BarChart
          chartData={barChartDataWeeklyRevenue}
          chartOptions={{
            ...lineChartOptionsTotalSpent,
            categories: ['MON', 'TUE', 'WED', 'THU', 'FRI', 'SAT', 'SUN'],
          }}
          height={240}
        />
      </div>
    </Card>
  );
}
