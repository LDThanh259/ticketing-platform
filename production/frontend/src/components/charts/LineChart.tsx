import type { ChartOptions, ChartSeries } from './types';

export interface LineChartProps {
  chartData: ChartSeries[];
  chartOptions?: ChartOptions;
  height?: number | string;
}

const VIEWBOX_WIDTH = 320;
const VIEWBOX_HEIGHT = 160;

export function LineChart({ chartData, chartOptions, height = '100%' }: LineChartProps) {
  const colors = chartOptions?.colors ?? ['var(--tbx-accent)'];
  const categories = chartOptions?.categories ?? [];
  const allValues = chartData.flatMap((series) => series.data);
  const max = Math.max(...allValues, 1);
  const min = Math.min(...allValues, 0);
  const range = max - min || 1;
  const count = Math.max(categories.length, ...chartData.map((series) => series.data.length), 2);

  const point = (value: number, index: number): [number, number] => [
    (index / (count - 1)) * VIEWBOX_WIDTH,
    VIEWBOX_HEIGHT - ((value - min) / range) * (VIEWBOX_HEIGHT - 20) - 10,
  ];

  return (
    <div className="ui-chart ui-chart-line" style={{ height }}>
      <svg viewBox={`0 0 ${VIEWBOX_WIDTH} ${VIEWBOX_HEIGHT}`} preserveAspectRatio="none">
        {chartData.map((series, seriesIndex) => {
          const points = series.data.map((value, index) => point(value, index).join(',')).join(' ');
          return (
            <g key={series.name}>
              <polyline
                points={points}
                fill="none"
                stroke={colors[seriesIndex % colors.length]}
                strokeWidth={2.5}
                strokeLinejoin="round"
                strokeLinecap="round"
              />
              {series.data.map((value, index) => {
                const [x, y] = point(value, index);
                return (
                  <circle
                    key={index}
                    cx={x}
                    cy={y}
                    r={3}
                    fill="#fff"
                    stroke={colors[seriesIndex % colors.length]}
                    strokeWidth={2}
                  />
                );
              })}
            </g>
          );
        })}
      </svg>
      {categories.length > 0 ? (
        <div className="ui-chart-categories">
          {categories.map((category) => (
            <span key={category}>{category}</span>
          ))}
        </div>
      ) : null}
    </div>
  );
}
