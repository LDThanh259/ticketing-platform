import { useEffect, useState } from 'react';
import { Link, useNavigate, useSearchParams } from 'react-router-dom';
import CatalogEventCard from '../catalog/CatalogEventCard';
import type { CatalogDisplayEvent } from '../catalog/catalogUtils';
import { LoadingState } from '../components/ui/LoadingState';
import { EmptyState } from '../components/ui/EmptyState';
import { ErrorState } from '../shared/ErrorState';
import { fetchHomeApiEvents } from './homeApi';

export function HomePage() {
  const [searchParams] = useSearchParams();
  const navigate = useNavigate();
  const [events, setEvents] = useState<CatalogDisplayEvent[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState(false);
  const [attempt, setAttempt] = useState(0);

  useEffect(() => {
    const controller = new AbortController();
    setLoading(true);
    setError(false);
    fetchHomeApiEvents(controller.signal)
      .then((list) => { if (!controller.signal.aborted) setEvents(list); })
      .catch(() => { if (!controller.signal.aborted) setError(true); })
      .finally(() => { if (!controller.signal.aborted) setLoading(false); });
    return () => controller.abort();
  }, [attempt]);

  const q = (searchParams.get('q') ?? '').trim().toLowerCase();
  const groups = new Map<string, CatalogDisplayEvent[]>();
  for (const event of events) {
    if (q && !`${event.title} ${event.location} ${event.category}`.toLowerCase().includes(q)) continue;
    const group = groups.get(event.category) ?? [];
    group.push(event);
    groups.set(event.category, group);
  }

  return (
    <div className="min-h-full bg-base">
      <div className="mx-auto w-full max-w-page space-y-8 px-4 py-8">
        <header>
          <h1 className="text-2xl font-black text-ink">Khám phá sự kiện</h1>
          <p className="mt-2 text-sm text-muted">Sự kiện đã công bố và đã kết thúc, theo danh mục từ ban tổ chức.</p>
          <Link className="mt-3 inline-block text-accent" to={`/catalog${q ? `?${new URLSearchParams({ q: searchParams.get('q') ?? '' })}` : ''}`}>
            Xem tất cả sự kiện
          </Link>
        </header>
        {loading && <LoadingState label="Đang tải sự kiện..." />}
        {!loading && error && <ErrorState onRetry={() => setAttempt((value) => value + 1)} />}
        {!loading && !error && groups.size === 0 && (
          <EmptyState title={q ? 'Không tìm thấy sự kiện phù hợp' : 'Chưa có sự kiện'} hint={q ? 'Thử tìm kiếm với từ khoá khác.' : 'Vui lòng quay lại sau.'} />
        )}
        {!loading && !error && Array.from(groups, ([category, list]) => (
          <section key={category} aria-label={category}>
            <h2 className="mb-4 text-xl font-bold text-ink">{category}</h2>
            <div className="grid grid-cols-1 gap-4 sm:grid-cols-2 lg:grid-cols-3 xl:grid-cols-4">
              {list.map((event) => (
                <CatalogEventCard key={event.id} event={event} onSelect={() => navigate(`/event/${event.id}`)} />
              ))}
            </div>
          </section>
        ))}
      </div>
    </div>
  );
}
