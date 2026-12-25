import type { ReactNode } from 'react';
import { CalendarDays, MapPin } from 'lucide-react';
import './ticketPaper.css';

export type TicketPaperFact = { label: string; value: string; large?: boolean };

/**
 * Tấm vé nền giấy trắng — dùng chung cho bước Nhận vé của checkout và trang chi tiết trong Vé
 * của tôi, để vé trông như nhau dù xem lúc vừa mua hay mở lại sau. Nền trắng còn giúp máy soát
 * vé đọc mã QR và giữ nguyên khi in.
 */
export function TicketPaperCard({
  eyebrow,
  indexLabel,
  title,
  titleId,
  showTime,
  venueName,
  venueAddress,
  facts,
  holder,
  qr,
  footer,
  className = '',
}: {
  eyebrow: string;
  indexLabel?: string;
  title: string;
  titleId?: string;
  showTime: string;
  venueName: string;
  venueAddress?: string;
  facts: TicketPaperFact[];
  holder?: { label: string; value: string };
  qr: ReactNode;
  footer?: ReactNode;
  className?: string;
}) {
  return (
    <article className={`ticket-paper ${className}`} aria-labelledby={titleId}>
      <div className="ticket-paper-top">
        <span>{eyebrow}</span>
        {indexLabel && <span>{indexLabel}</span>}
      </div>
      <h2 id={titleId} className="ticket-paper-title">{title}</h2>
      <div className="ticket-paper-body">
        <div className="ticket-paper-info">
          <p className="ticket-paper-line">
            <CalendarDays aria-hidden="true" />
            <span>{showTime}</span>
          </p>
          <p className="ticket-paper-line">
            <MapPin aria-hidden="true" />
            <span>
              {venueName}
              {venueAddress && <span className="ticket-paper-muted">{venueAddress}</span>}
            </span>
          </p>
          {facts.length > 0 && (
            <dl className="ticket-paper-facts">
              {facts.map((fact) => (
                <div key={fact.label}>
                  <dt>{fact.label}</dt>
                  <dd className={fact.large ? 'is-large' : undefined}>{fact.value}</dd>
                </div>
              ))}
            </dl>
          )}
          {holder && (
            <div className="ticket-paper-holder">
              <p>{holder.label}</p>
              <p>{holder.value}</p>
            </div>
          )}
        </div>
        <div className="ticket-paper-qr">{qr}</div>
      </div>
      {footer && <div className="ticket-paper-footer">{footer}</div>}
    </article>
  );
}
