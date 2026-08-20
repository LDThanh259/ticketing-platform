import type { ChartOptions, ChartSeries } from './types';

export interface BarChartProps {
  chartData: ChartSeries[];
  chartOptions?: ChartOptions;
  height?: number | string;
}

export function BarChart({ chartData, chartOptions, height = '100%' }: BarChartProps) {
  const colors = chartOptions?.colors ?? ['var(--tbx-accent)'];
  const stacked = chartOptions?.stacked ?? false;
  const categories = chartOptions?.categories ?? [];
  const allValues = chartData.flatMap((series) => series.data);
  const max = Math.max(...allValues, 1);
  const count = Math.max(categories.length, ...chartData.map((series) => series.data.length), 0);

  return (
    <div className="ui-chart ui-chart-bar" style={{ height }}>
      {Array.from({ length: count }, (_, index) => (
        <div key={index} className="ui-chart-col">
          <div className="ui-chart-col-bars">
            {chartData.map((series, seriesIndex) => (
              <div
                key={series.name}
                className="ui-chart-bar-seg"
                style={{
                  height: `${((series.data[index] ?? 0) / max) * 100}%`,
                  background: colors[seriesIndex % colors.length],
                  ...(stacked ? {} : { minHeight: series.data[index] ? '4px' : '0px' }),
                }}
                title={`${series.name}: ${series.data[index] ?? 0}`}
              />
            ))}
          </div>
          {categories[index] ? <span className="ui-chart-label">{categories[index]}</span> : null}
        </div>
      ))}
    </div>
  );
}
