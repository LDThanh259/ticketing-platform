import { useEffect, useRef, useState } from 'react';

/**
 * Đo bề rộng thật của khung chứa.
 * Biểu đồ phải vẽ theo PIXEL THẬT chứ không phải viewBox co sẵn: nếu ép
 * `preserveAspectRatio`/scale thì chữ trong nhãn bị méo, và khoảng cách giữa
 * các nhãn không còn khớp với bề rộng cột nên nhãn chồng lấn.
 */
export function useElementWidth<T extends HTMLElement>(): [React.RefObject<T>, number] {
  const ref = useRef<T>(null);
  const [width, setWidth] = useState(0);

  useEffect(() => {
    const node = ref.current;
    if (!node) return;
    setWidth(node.clientWidth);
    if (typeof ResizeObserver === 'undefined') return;
    const observer = new ResizeObserver((entries) => {
      for (const entry of entries) setWidth(entry.contentRect.width);
    });
    observer.observe(node);
    return () => observer.disconnect();
  }, []);

  return [ref, width];
}

export interface ColumnChartDatum {
  label: string;
  value: number;
  /** Nhãn chi tiết hiện trong <title> khi rê/chạm — không phụ thuộc tooltip. */
  caption?: string;
}

export interface ColumnChartProps {
  data: ColumnChartDatum[];
  height?: number;
  /** Bề rộng tối thiểu cho MỘT nhãn trục X. Quyết định có bỏ nhãn hay không. */
  labelWidth?: number;
  formatValue?: (value: number) => string;
  emptyLabel?: string;
}

const PAD_TOP = 18;
const PAD_BOTTOM = 26;
const PAD_LEFT = 0;
const PAD_RIGHT = 0;
const LABEL_HEIGHT = 16;
const GRID_STEP = 34;

/**
 * Cột thuần SVG, không thêm thư viện.
 *
 * Sửa lỗi nhãn chồng lấn: nhãn trục X chỉ hiện mỗi `stride` cột, với
 * `stride = ceil(n / số nhãn chở được theo bề rộng thật)`. Không thu nhỏ chữ
 * để nhồi — sàn 12px là giới hạn cứng (spec §5), nên bỏ nhãn thay vì thu nhỏ.
 * Lưới ngang cũng chỉ vẽ nhiều nhất `maxGrid` đường để không dày đặc.
 */
export function ColumnChart({
  data,
  height = 190,
  labelWidth = 64,
  formatValue = (value) => String(value),
  emptyLabel = 'Chưa có dữ liệu.',
}: ColumnChartProps) {
  const [ref, width] = useElementWidth<HTMLDivElement>();

  if (data.length === 0) {
    return (
      <div className="t-chart" ref={ref} style={{ minHeight: height }}>
        <p className="t-hint" style={{ paddingTop: 40, textAlign: 'center' }}>
          {emptyLabel}
        </p>
      </div>
    );
  }

  const w = Math.max(width, 240);
  const plotH = height - PAD_TOP - PAD_BOTTOM;
  const slot = (w - PAD_LEFT - PAD_RIGHT) / data.length;
  const barW = Math.max(4, Math.min(28, slot * 0.6));

  const maxValue = Math.max(1, ...data.map((point) => point.value));
  const maxGrid = Math.max(2, Math.min(4, Math.floor(plotH / GRID_STEP)));
  const gridValues = Array.from({ length: maxGrid + 1 }, (_, index) =>
    Math.round((maxValue / maxGrid) * index)
  );

  const fitLabels = Math.max(1, Math.floor((w - PAD_LEFT - PAD_RIGHT) / labelWidth));
  const stride = Math.max(1, Math.ceil(data.length / fitLabels));

  return (
    <div className="t-chart" ref={ref}>
      <svg
        width={w}
        height={height}
        viewBox={`0 0 ${w} ${height}`}
        role="img"
        aria-label={`Biểu đồ cột, ${data.length} mục`}
      >
        {gridValues.map((value) => {
          const y = PAD_TOP + plotH - (value / maxValue) * plotH;
          return (
            <line
              key={value}
              x1={PAD_LEFT}
              x2={w - PAD_RIGHT}
              y1={y}
              y2={y}
              stroke="var(--t-rule)"
              strokeWidth={1}
            />
          );
        })}

        {data.map((point, index) => {
          const barH = Math.max(point.value > 0 ? 2 : 0, (point.value / maxValue) * plotH);
          const x = PAD_LEFT + slot * index + (slot - barW) / 2;
          const y = PAD_TOP + plotH - barH;
          const showLabel = index % stride === 0;
          return (
            <g key={`${point.label}-${index}`}>
              <rect
                className="t-gbar"
                x={x}
                y={y}
                width={barW}
                height={barH}
                fill="var(--t-raise)"
                stroke="var(--t-rule)"
              >
                <title>{point.caption ?? `${point.label}: ${formatValue(point.value)}`}</title>
              </rect>
              {showLabel && (
                <text
                  x={PAD_LEFT + slot * index + slot / 2}
                  y={height - PAD_BOTTOM + LABEL_HEIGHT}
                  textAnchor="middle"
                  fontSize={12}
                  fill="var(--t-dim)"
                >
                  {point.label}
                </text>
              )}
            </g>
          );
        })}
      </svg>
    </div>
  );
}
