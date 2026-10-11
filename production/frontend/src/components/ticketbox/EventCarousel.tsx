import { useEffect, useRef, useState } from 'react';
import type { TicketingEvent } from '../../home/eventsData';
import { formatPrice } from '../../home/eventsData';
import { getCategoryName } from '../../shared/eventCategories';

interface EventCarouselProps {
  events: TicketingEvent[];
  onSelect?: (event: TicketingEvent) => void;
  intervalMs?: number;
}

/**
 * Hero carousel: ảnh lớn, overlay gradient, CTA rõ ràng. Tự động chuyển slide,
 * dừng khi hover, có nút điều hướng + chấm trạng thái.
 */
export function EventCarousel({
  events,
  onSelect,
  intervalMs = 6000,
}: EventCarouselProps) {
  const [index, setIndex] = useState(0);
  const [paused, setPaused] = useState(false);
  const timerRef = useRef<number | null>(null);

  const count = events.length;
  const current = events[Math.min(index, Math.max(count - 1, 0))];

  useEffect(() => {
    if (paused || count <= 1) {
      return undefined;
    }

    timerRef.current = window.setInterval(() => {
      setIndex((prev) => (prev + 1) % count);
    }, intervalMs);

    return () => {
      if (timerRef.current !== null) {
        window.clearInterval(timerRef.current);
      }
    };
  }, [paused, count, intervalMs]);

  if (count === 0) {
    return null;
  }

  const goTo = (next: number) => setIndex(((next % count) + count) % count);

  return (
    <div
      className="tb-carousel"
      onMouseEnter={() => setPaused(true)}
      onMouseLeave={() => setPaused(false)}
    >
      <div className="tb-carousel-slide">
        <img src={current.image} alt={current.title} />
        <div className="tb-carousel-overlay" />
        <div className="tb-carousel-content">
          <span className="tb-carousel-cat">{getCategoryName(current.category)}</span>
          <h2 className="tb-carousel-title">{current.title}</h2>
          <div className="tb-carousel-meta">
            <span>🕒 {current.dateLabel}</span>
            <span>📍 {current.venue}, {current.city}</span>
            <span>
              💰 {formatPrice(current.priceFrom, current.currency)}
            </span>
          </div>
          <button
            type="button"
            className="tb-carousel-cta"
            onClick={() => onSelect?.(current)}
          >
            Mua vé ngay
          </button>
        </div>
      </div>

      <button
        type="button"
        className="tb-carousel-arrow tb-prev"
        onClick={() => goTo(index - 1)}
        aria-label="Sự kiện trước"
      >
        ‹
      </button>
      <button
        type="button"
        className="tb-carousel-arrow tb-next"
        onClick={() => goTo(index + 1)}
        aria-label="Sự kiện tiếp theo"
      >
        ›
      </button>

      <div className="tb-carousel-dots" role="tablist" aria-label="Chọn sự kiện nổi bật">
        {events.map((event, i) => (
          <button
            key={event.id}
            type="button"
            className={`tb-dot${i === index ? ' tb-dot-active' : ''}`}
            onClick={() => goTo(i)}
            aria-label={event.title}
            aria-selected={i === index}
            role="tab"
          />
        ))}
      </div>
    </div>
  );
}
