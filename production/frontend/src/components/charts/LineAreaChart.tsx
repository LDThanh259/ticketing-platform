import type { ChartOptions, ChartSeries } from './types';

export interface LineAreaChartProps {
  chartData: ChartSeries[];
  chartOptions?: ChartOptions;
  height?: number | string;
}

const VIEWBOX_WIDTH = 320;
const VIEWBOX_HEIGHT = 160;

export function LineAreaChart({ chartData, chartOptions, height = '100%' }: LineAreaChartProps) {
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
    <div className="ui-chart ui-chart-area" style={{ height }}>
      <svg viewBox={`0 0 ${VIEWBOX_WIDTH} ${VIEWBOX_HEIGHT}`} preserveAspectRatio="none">
        <defs>
          {chartData.map((series, index) => (
            <linearGradient key={series.name} id={`area-fill-${index}`} x1="0" y1="0" x2="0" y2="1">
              <stop offset="0%" stopColor={colors[index % colors.length]} stopOpacity="0.35" />
              <stop offset="100%" stopColor={colors[index % colors.length]} stopOpacity="0.02" />
            </linearGradient>
          ))}
        </defs>
        {chartData.map((series, seriesIndex) => {
          const linePoints = series.data
            .map((value, index) => point(value, index).join(','))
            .join(' ');
          const areaPoints = `${point(series.data[0] ?? 0, 0).join(',')} ${linePoints} ${
            point(series.data[series.data.length - 1] ?? 0, series.data.length - 1)[0]
          },${VIEWBOX_HEIGHT} 0,${VIEWBOX_HEIGHT}`;
          return (
            <g key={series.name}>
              <polygon points={areaPoints} fill={`url(#area-fill-${seriesIndex})`} />
              <polyline
                points={linePoints}
                fill="none"
                stroke={colors[seriesIndex % colors.length]}
                strokeWidth={2.5}
                strokeLinejoin="round"
                strokeLinecap="round"
              />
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
