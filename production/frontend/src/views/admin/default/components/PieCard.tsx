import { Card } from '../../../../components/card/Card';
import { PieChart } from '../../../../components/charts/PieChart';
import { pieChartData, pieChartOptions } from '../../../../variables/charts';

export function PieCard() {
  return (
    <Card className="chart-card">
      <div className="chart-card-header">
        <div>
          <span className="mini-stat-label">Your Pie Chart</span>
          <strong className="chart-card-value">Storage</strong>
        </div>
      </div>
      <div className="chart-card-body chart-card-center">
        <PieChart
          data={pieChartData}
          labels={pieChartOptions.labels}
          colors={pieChartOptions.colors}
          size={170}
        />
      </div>
    </Card>
  );
}
