import { CalendarDays } from 'lucide-react';
import { Link } from 'react-router-dom';
import type { CatalogDisplayEvent } from './catalogUtils';
import { formatPrice, placeholderImage } from './catalogUtils';

interface CatalogEventCardProps {
  event: CatalogDisplayEvent;
  past?: boolean;
  ongoing?: boolean;
  priority?: boolean;
  eager?: boolean;
  onSelect?: (event: CatalogDisplayEvent) => void;
}

/**
 * Ticketbox-style event card used in the Catalog grid.
 * Dark theme, green accent, date badge on thumbnail.
 */
export default function CatalogEventCard({ event, past = false, ongoing = false, priority = false, eager = false, onSelect }: CatalogEventCardProps) {
  return (
    <Link
      to={`/event/${event.id}`}
      data-catalog-event={event.id}
      className="group h-full cursor-pointer rounded-xl focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-accent focus-visible:ring-offset-2 focus-visible:ring-offset-base"
      onClick={(e) => {
        if (onSelect && !e.ctrlKey && !e.metaKey && !e.shiftKey && !e.altKey && e.button === 0) {
          e.preventDefault();
          onSelect?.(event);
        }
      }}
      aria-label={`${event.title} — ${event.dateLabel}`}
    >
      {/* thumbnail */}
      <div className="relative aspect-[16/9] overflow-hidden rounded-xl bg-base-light">
        <img
          src={event.image}
          alt=""
          loading={priority || eager ? 'eager' : 'lazy'}
          {...{ fetchpriority: priority ? 'high' : 'auto' }}
          decoding="async"
          width={640}
          height={360}
          className="h-full w-full object-cover transition duration-500 group-hover:scale-105"
          onError={(e) => {
            const img = e.currentTarget;
            if (!img.dataset.fallback) {
              img.dataset.fallback = '1';
              img.src = placeholderImage(event.title);
            }
          }}
        />
        {ongoing && <span className="absolute right-0 top-0 inline-flex items-center gap-1.5 rounded-bl-lg bg-red-600 px-2.5 py-1 text-xs font-bold text-white"><span aria-hidden="true" className="h-1.5 w-1.5 animate-pulse rounded-full bg-white" />Đang diễn ra</span>}
        {past && <span className="absolute right-0 top-0 rounded-bl-lg bg-orange-500 px-2.5 py-1 text-xs font-bold text-white">Đã diễn ra</span>}
      </div>

      {/* body */}
      <div className="flex min-h-[132px] flex-col gap-2 pt-3">
        <h3 className="line-clamp-2 min-h-[2.6em] text-sm font-bold leading-snug text-ink transition-colors group-hover:text-accent">
          {event.title}
        </h3>
        <span className="text-sm font-semibold tabular-nums text-accent">
          Từ {formatPrice(event.priceFrom, event.currency)}
        </span>
        <div className="mt-auto flex items-center gap-2 text-sm text-ink/80">
          <CalendarDays aria-hidden="true" className="h-4 w-4 shrink-0 text-white/80" />
          <span>{event.dateLabel}</span>
        </div>
      </div>
    </Link>
  );
}
