export interface PieChartProps {
  data: number[];
  labels?: string[];
  colors?: string[];
  size?: number;
}

export function PieChart({
  data,
  labels = [],
  colors = ['var(--tbx-accent)', 'var(--tbx-info)', 'var(--tbx-dim)'],
  size = 160,
}: PieChartProps) {
  const total = data.reduce((sum, value) => sum + value, 0) || 1;
  let acc = 0;
  const stops = data.map((value, index) => {
    const start = (acc / total) * 360;
    acc += value;
    const end = (acc / total) * 360;
    return `${colors[index % colors.length]} ${start}deg ${end}deg`;
  });

  return (
    <div className="ui-chart-pie-wrap">
      <div
        className="ui-chart-pie"
        role="img"
        aria-label={labels.join(', ') || 'Pie chart'}
        style={{ width: size, height: size, background: `conic-gradient(${stops.join(', ')})` }}
      />
      {labels.length > 0 ? (
        <div className="ui-chart-legend">
          {labels.map((label, index) => (
            <span key={label}>
              <i style={{ background: colors[index % colors.length] }} />
              {label}
            </span>
          ))}
        </div>
      ) : null}
    </div>
  );
}
