import { CalendarDays } from 'lucide-react';
import { Link } from 'react-router-dom';
import type { CatalogDisplayEvent } from './catalogUtils';
import { imageSrcSet, placeholderImage } from './catalogUtils';

import { getEventPresentation } from './eventPresentation';
import { EventPrice } from '../components/common/EventPrice';
import { EventStatusBadges } from '../components/common/EventStatusBadges';

interface CatalogEventCardProps {
  event: CatalogDisplayEvent;
  priority?: boolean;
  eager?: boolean;
  onSelect?: (event: CatalogDisplayEvent) => void;
}

/**
 * Ticketbox-style event card used in the Catalog grid.
 * Dark theme, green accent, date badge on thumbnail.
 */
export default function CatalogEventCard({ event, priority = false, eager = false, onSelect }: CatalogEventCardProps) {
  const presentation = getEventPresentation(event);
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
          srcSet={imageSrcSet(event.image)}
          sizes="(min-width: 1024px) 25vw, (min-width: 640px) 50vw, 100vw"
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
              img.removeAttribute('srcset');
              img.src = placeholderImage(event.title);
            }
          }}
        />
        <EventStatusBadges badges={presentation.badges} />
      </div>

      {/* body */}
      <div className="flex min-h-[132px] flex-col gap-2 pt-3">
        <h3 className="line-clamp-2 min-h-[2.6em] text-sm font-bold leading-snug text-ink transition-colors group-hover:text-accent">
          {event.title}
        </h3>
        <EventPrice price={presentation.price} currency={event.currency} />
        <div className="mt-auto flex items-center gap-2 text-sm text-ink/80">
          <CalendarDays aria-hidden="true" className="h-4 w-4 shrink-0 text-white/80" />
          <span>{event.dateLabel}</span>
        </div>
      </div>
    </Link>
  );
}
