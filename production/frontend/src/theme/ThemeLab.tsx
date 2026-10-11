/**
 * Theme Lab — trang test nhỏ cho bộ token --tbx-* (dark/green, đồng bộ Home).
 *
 * Mục đích (Phase 1–2 của kế hoạch refactor admin):
 * - Verify các class Tailwind mới (bg-surface, text-accent, rounded-full, ...)
 *   render đúng màu từ CSS variables.
 * - Showcase bộ component dùng chung (Button, Badge, StatCard, EmptyState,
 *   LoadingState) để review trước khi nhân rộng ra các trang (Phase 4).
 *
 * Trang này không phụ thuộc API — render thuần từ token/component.
 */
import { Button } from '../components/ui/Button';
import { Badge } from '../components/ui/Badge';
import { StatCard } from '../components/ui/StatCard';
import { EmptyState } from '../components/ui/EmptyState';
import { LoadingState } from '../components/ui/LoadingState';
import { Search, Users } from 'lucide-react';

const swatches: { label: string; className: string; note: string }[] = [
  { label: 'bg', className: 'bg-bg', note: 'Nền chính (body)' },
  { label: 'surface', className: 'bg-surface', note: 'Card / panel' },
  { label: 'surface-elevated', className: 'bg-surface-elevated', note: 'Hover / elevated' },
  { label: 'accent', className: 'bg-accent', note: 'Xanh lá thương hiệu' },
  { label: 'accent-600', className: 'bg-accent-600', note: 'Hover accent' },
  { label: 'accent-soft', className: 'bg-accent-soft', note: 'Nền nhạt cho badge/icon' },
];

const textSamples: { label: string; className: string }[] = [
  { label: 'ink', className: 'text-ink' },
  { label: 'muted', className: 'text-muted' },
  { label: 'dim', className: 'text-dim' },
  { label: 'accent', className: 'text-accent' },
];

export default function ThemeLab() {
  return (
    <section className="t-stack" aria-labelledby="theme-lab-title">
      <div className="page-header">
        <div>
          <h2 className="page-title" id="theme-lab-title">
            Thử giao diện
          </h2>
          <p className="page-subtitle">Xem trước token và component dùng chung của admin.</p>
        </div>
      </div>

      <div className="view-grid-2">
        <div className="card">
          <h3 className="card-heading">Surfaces & accent</h3>
          <div className="badge-list">
            {swatches.map((s) => (
              <span
                key={s.label}
                title={s.note}
                className="badge"
                style={{
                  background: 'var(--tbx-surface-elevated)',
                  color: 'var(--tbx-muted)',
                  border: '1px solid var(--tbx-border)',
                }}
              >
                <i
                  className={s.className}
                  style={{
                    display: 'inline-block',
                    width: 12,
                    height: 12,
                    borderRadius: 'var(--tbx-radius-full)',
                    marginRight: 6,
                  }}
                />
                {s.label}
              </span>
            ))}
          </div>
          <p className="empty-hint" style={{ marginTop: '0.75rem' }}>
            Class Tailwind: {swatches.map((s) => s.className).join(', ')}
          </p>
        </div>

        <div className="card">
          <h3 className="card-heading">Text & radius</h3>
          {textSamples.map((t) => (
            <p key={t.label} className={t.className} style={{ margin: '0.35rem 0' }}>
              {t.label} — chữ mẫu trên nền tối (Aa 123)
            </p>
          ))}
          <div
            style={{ display: 'flex', gap: '0.75rem', alignItems: 'center', marginTop: '0.75rem' }}
          >
            <span
              className="rounded-full"
              style={{
                border: '1px solid var(--tbx-border)',
                background: 'var(--tbx-surface-elevated)',
                padding: '0.3rem 0.9rem',
                fontSize: '0.85rem',
                color: 'var(--tbx-muted)',
              }}
            >
              <span className="text-accent font-bold">Env:</span> development
            </span>
            <span
              className="rounded"
              style={{
                border: '1px solid var(--tbx-border)',
                background: 'var(--tbx-surface-elevated)',
                padding: '0.3rem 0.9rem',
                fontSize: '0.85rem',
                color: 'var(--tbx-muted)',
              }}
            >
              <code>rounded</code> = 12px
            </span>
          </div>
          <p className="empty-hint" style={{ marginTop: '0.75rem' }}>
            <code>rounded-full</code> → var(--tbx-radius-full), <code>rounded</code> →
            var(--tbx-radius)
          </p>
        </div>
      </div>

      <div className="card">
        <h3 className="card-heading">Component: Button, Badge</h3>
        <div style={{ display: 'flex', gap: '0.75rem', flexWrap: 'wrap', alignItems: 'center' }}>
          <Button>Primary (accent)</Button>
          <Button variant="secondary">Secondary</Button>
          <Button variant="ghost">Ghost</Button>
          <Button variant="danger">Danger</Button>
          <Button size="sm">Small</Button>
          <Badge tone="accent">Module: identity</Badge>
          <Badge tone="active">Active</Badge>
          <Badge tone="locked">Locked</Badge>
          <Badge tone="banned">Banned</Badge>
          <Badge tone="disabled">Disabled</Badge>
        </div>
      </div>

      <div className="view-grid-2">
        <div className="view-stack">
          <StatCard
            label="Total Users"
            value="1,234"
            growth="+12%"
            icon={<Users aria-hidden="true" />}
          />
          <EmptyState
            icon={<Search aria-hidden="true" />}
            title="Không có bản ghi"
            hint="Thử đổi bộ lọc hoặc tạo mới."
          />
        </div>
        <div className="card">
          <h3 className="card-heading">LoadingState</h3>
          <LoadingState label="Đang tải danh sách..." />
        </div>
      </div>
    </section>
  );
}
