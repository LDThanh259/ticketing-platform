import { CalendarDays, MapPin } from 'lucide-react'
import { Link } from 'react-router-dom'
import type { SupportedCurrency } from '../../shared/money'
import Badge from './Badge'
import type { EventBadge } from '../../catalog/eventPresentation'
import { EventStatusBadges } from './EventStatusBadges'
import { EventPrice } from './EventPrice'
import { imageSrcSet } from '../../catalog/catalogUtils'

interface EventCardProps {
  id: string
  image: string
  title: string
  price: number | null
  /** Tiền tệ của `price`; thiếu = VND. */
  currency?: SupportedCurrency
  date: string
  badge?: string
  rank?: number
  location?: string
  /** sự kiện đã kết thúc → ảnh xám + nhãn "Đã kết thúc" */
  ended?: boolean
  statusBadges?: EventBadge[]
}


/**
 * Reusable event card: 4:3 image (with optional rank number overlapped),
 * bold 2-line title, green price and a small calendar date row.
 * Click navigates to /event/:id via react-router Link.
 */
export default function EventCard({
  id,
  image,
  title,
  price,
  currency,
  date,
  badge,
  rank,
  location,
  ended = false,
  statusBadges,
}: EventCardProps) {
  return (
    <Link
      to={`/event/${id}`}
      className="group flex flex-col overflow-hidden rounded-card bg-base-card shadow-card transition duration-300 hover:-translate-y-1 hover:shadow-cardhover"
    >
      <div className="relative aspect-[4/3] overflow-hidden">
        <img
          src={image}
          srcSet={imageSrcSet(image)}
          sizes="(min-width: 1024px) 25vw, (min-width: 640px) 50vw, 100vw"
          alt={title}
          loading="lazy"
          decoding="async"
          width={640}
          height={480}
          className={`h-full w-full object-cover transition duration-500 group-hover:scale-105 ${ended ? 'opacity-60 grayscale' : ''}`}
        />
        {/* ranking number with green outline */}
        {rank !== undefined && (
          <span
            aria-hidden
            className="absolute left-2 top-2 select-none text-6xl font-black italic leading-none"
            style={{
              WebkitTextStroke: '2.5px #00e676',
              color: 'rgba(13, 15, 16, 0.55)',
            }}
          >
            {rank}
          </span>
        )}
        <EventStatusBadges badges={statusBadges ?? (ended ? [{ label: 'Đã kết thúc', tone: 'ended' }] : [])} />
        {!statusBadges?.length && !ended && badge && <Badge className="absolute right-2 top-2">{badge}</Badge>}
        <div className="absolute inset-x-0 bottom-0 h-10 bg-gradient-to-t from-black/60 to-transparent" />
      </div>

      <div className="flex flex-1 flex-col gap-1.5 p-3.5">
        <h3 className="line-clamp-2 text-[15px] font-semibold leading-snug text-white transition group-hover:text-brand">
          {title}
        </h3>
        <EventPrice price={price} currency={currency} />
        {/* Ngày và địa điểm mỗi thứ một dòng: nhét chung một hàng thì địa điểm dài sẽ
            bóp ngày ("Chủ nhật, 02:00 · 29/11") xuống 3 dòng.
            `mt-auto` đẩy cụm này xuống đáy, để khoảng trống (nếu tiêu đề chỉ 1 dòng)
            nằm giữa giá và ngày — giá luôn sát tiêu đề. */}
        <div className="mt-auto flex flex-col gap-1 pt-1 text-xs text-muted">
          <span className="flex items-center gap-1.5">
            <CalendarDays aria-hidden="true" className="h-3.5 w-3.5 shrink-0 text-brand" />
            <span className="whitespace-nowrap">{date}</span>
          </span>
          {location && (
            <span className="flex min-w-0 items-center gap-1.5">
              <MapPin aria-hidden="true" className="h-3.5 w-3.5 shrink-0 text-muted/60" />
              <span className="min-w-0 truncate">{location}</span>
            </span>
          )}
        </div>
      </div>
    </Link>
  )
}
