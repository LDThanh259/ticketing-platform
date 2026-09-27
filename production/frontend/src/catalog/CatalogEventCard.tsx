import { CalendarDays, MapPin } from 'lucide-react';
import type { CatalogDisplayEvent } from './catalogUtils';
import { formatPrice, placeholderImage } from './catalogUtils';

interface CatalogEventCardProps {
  event: CatalogDisplayEvent;
  onSelect?: (event: CatalogDisplayEvent) => void;
}

/**
 * Ticketbox-style event card used in the Catalog grid.
 * Dark theme, green accent, date badge on thumbnail.
 */
export default function CatalogEventCard({ event, onSelect }: CatalogEventCardProps) {
  return (
    <article
      className="group cursor-pointer overflow-hidden rounded-card border border-border bg-surface transition hover:-translate-y-1 hover:border-accent/60 hover:shadow-cardhover"
      onClick={() => onSelect?.(event)}
      role="button"
      tabIndex={0}
      onKeyDown={(e) => {
        if (e.key === 'Enter' || e.key === ' ') {
          e.preventDefault();
          onSelect?.(event);
        }
      }}
      aria-label={`${event.title} — ${event.dateLabel}`}
    >
      {/* thumbnail */}
      <div className="relative aspect-[16/9] overflow-hidden bg-base-light">
        <img
          src={event.image}
          alt={event.title}
          loading="lazy"
          className="h-full w-full object-cover transition duration-500 group-hover:scale-105"
          onError={(e) => {
            const img = e.currentTarget;
            if (!img.dataset.fallback) {
              img.dataset.fallback = '1';
              img.src = placeholderImage(event.title);
            }
          }}
        />
        <span className="absolute left-3 top-3 rounded-full bg-black/70 px-3 py-1 text-[11px] font-bold text-white backdrop-blur">
          {event.category}
        </span>
        <span className="absolute bottom-3 left-3 flex flex-col items-center rounded-lg bg-white px-2.5 py-1.5 leading-none shadow-card">
          <span className="text-base font-black text-accent">{event.dateDay}</span>
          <span className="text-[10px] font-bold uppercase text-muted">{event.dateMonth}</span>
        </span>
        {event.mode === 1 && (
          <span className="absolute right-3 top-3 rounded-full bg-accent px-2.5 py-1 text-[10px] font-bold text-black">
            ONLINE
          </span>
        )}
      </div>

      {/* body */}
      <div className="flex flex-col gap-2 p-4">
        <h3 className="line-clamp-2 min-h-[2.6em] text-[15px] font-bold leading-snug text-ink">
          {event.title}
        </h3>
        <div className="flex items-center gap-1.5 text-xs text-muted">
          <MapPin className="h-3.5 w-3.5 shrink-0 text-accent" />
          <span className="truncate">{event.location}</span>
        </div>
        <div className="flex items-center gap-1.5 text-xs text-muted">
          <CalendarDays className="h-3.5 w-3.5 shrink-0 text-accent" />
          <span>{event.dateLabel}</span>
        </div>

        <div className="mt-auto flex items-baseline justify-between border-t border-dashed border-border pt-2.5">
          <span className="text-[11px] text-muted">Giá vé từ</span>
          <span className={`text-[15px] font-extrabold ${event.priceFrom <= 0 ? 'text-accent' : 'text-accent'}`}>
            {formatPrice(event.priceFrom, event.currency)}
          </span>
        </div>
      </div>
    </article>
  );
}
