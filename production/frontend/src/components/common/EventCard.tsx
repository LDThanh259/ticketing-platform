import { CalendarDays } from 'lucide-react'
import { Link } from 'react-router-dom'
import { formatAmount, type SupportedCurrency } from '../../shared/money'
import Badge from './Badge'

interface EventCardProps {
  id: string
  image: string
  title: string
  price: number
  /** Tiền tệ của `price`; thiếu = VND. */
  currency?: SupportedCurrency
  date: string
  badge?: string
  rank?: number
  location?: string
  /** sự kiện đã kết thúc → ảnh xám + nhãn "Đã kết thúc" */
  ended?: boolean
}

const formatPrice = (price: number, currency?: SupportedCurrency) => formatAmount(price, currency)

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
}: EventCardProps) {
  return (
    <Link
      to={`/event/${id}`}
      className="group block overflow-hidden rounded-card bg-base-card shadow-card transition duration-300 hover:-translate-y-1 hover:shadow-cardhover"
    >
      <div className="relative aspect-[4/3] overflow-hidden">
        <img
          src={image}
          alt={title}
          loading="lazy"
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
        {ended ? (
          <Badge className="absolute right-2 top-2 !bg-orange-500/90">Đã kết thúc</Badge>
        ) : (
          badge && <Badge className="absolute right-2 top-2">{badge}</Badge>
        )}
        <div className="absolute inset-x-0 bottom-0 h-10 bg-gradient-to-t from-black/60 to-transparent" />
      </div>

      <div className="flex flex-col gap-2 p-3.5">
        <h3 className="line-clamp-2 min-h-[2.75rem] text-[15px] font-semibold leading-snug text-white transition group-hover:text-brand">
          {title}
        </h3>
        <p className="text-sm font-bold text-brand">
          Từ&nbsp;<span className="text-base">{formatPrice(price, currency)}</span>
        </p>
        <div className="flex items-center gap-1.5 text-xs text-muted">
          <CalendarDays className="h-3.5 w-3.5 text-brand" />
          <span>{date}</span>
          {location && (
            <>
              <span className="text-muted/40">•</span>
              <span className="truncate">{location}</span>
            </>
          )}
        </div>
      </div>
    </Link>
  )
}
