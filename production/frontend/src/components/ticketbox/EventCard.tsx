import type { TicketingEvent } from '../../home/eventsData';
import { formatPrice } from '../../home/eventsData';
import { getCategoryName } from '../../shared/eventCategories';

interface EventCardProps {
  event: TicketingEvent;
  onSelect?: (event: TicketingEvent) => void;
}

/** Event card: ảnh, badge danh mục, ngày giờ, tên, địa điểm, giá vé từ... */
export function EventCard({ event, onSelect }: EventCardProps) {
  return (
    <article
      className="tb-event-card"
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
      <div className="tb-event-thumb">
        <img src={event.image} alt={event.title} loading="lazy" />
        <span className="tb-event-cat">{getCategoryName(event.category)}</span>
        <span className="tb-event-date" aria-hidden="true">
          <span className="tb-date-day">{event.dateDay}</span>
          <span className="tb-date-mon">{event.dateMonth}</span>
        </span>
      </div>

      <div className="tb-event-body">
        <h3 className="tb-event-title">{event.title}</h3>
        <div className="tb-event-meta">
          <span aria-hidden="true">📍</span>
          <span>
            {event.venue} · {event.city}
          </span>
        </div>
        <div className="tb-event-meta">
          <span aria-hidden="true">🕒</span>
          <span>{event.dateLabel}</span>
        </div>

        <div className="tb-event-price">
          <span className="tb-price-label">Giá vé từ</span>
          <span
            className={`tb-price-value${event.priceFrom <= 0 ? ' tb-price-free' : ''}`}
          >
            {formatPrice(event.priceFrom, event.currency)}
          </span>
        </div>
      </div>
    </article>
  );
}
