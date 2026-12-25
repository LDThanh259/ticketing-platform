import { CalendarDays } from 'lucide-react'
import { Link } from 'react-router-dom'
import type { Event } from '../../types'
import { EventPrice } from '../common/EventPrice'
import { EventStatusBadges } from '../common/EventStatusBadges'
import SectionHeader from '../common/SectionHeader'
import Badge from '../common/Badge'
import { imageSrcSet } from '../../catalog/catalogUtils'

interface TrendingEventsProps {
  /** optional filter applied to the ranked list (search) */
  filter?: (event: Event) => boolean
  /** event list — API events first, mock fallback after */
  events: Event[]
  moreHref?: string
}

/** 🔥 Sự kiện xu hướng — 4 horizontal cards with big ranked numbers 1-4 */
export default function TrendingEvents({ filter, events, moreHref = '/catalog?sort=trending' }: TrendingEventsProps) {
  const list = filter ? events.filter(filter) : events
  return (
    <section className="mx-auto w-full max-w-page px-4 pt-10 sm:pt-12">
      <SectionHeader title="🔥 Sự kiện xu hướng" showMore moreHref={moreHref} />
      <div className="grid grid-cols-1 gap-4 md:grid-cols-2">
        {list.map((ev) => (
          <Link
            key={ev.id}
            to={`/event/${ev.id}`}
            className="group flex overflow-hidden rounded-card bg-base-card shadow-card transition duration-300 hover:-translate-y-1 hover:shadow-cardhover"
          >
            {/* image + rank number */}
            <div className="relative w-2/5 shrink-0 overflow-hidden sm:w-[220px]">
              <img
                src={ev.image}
                srcSet={imageSrcSet(ev.image)}
                sizes="(min-width: 1024px) 25vw, (min-width: 640px) 50vw, 100vw"
                alt={ev.title}
                loading="lazy"
                decoding="async"
                width={440}
                height={330}
                className={`absolute inset-0 h-full w-full object-cover transition duration-500 group-hover:scale-105 ${ev.ended ? 'opacity-60 grayscale' : ''}`}
              />
              <span
                aria-hidden
                className="absolute left-2 top-1 select-none text-6xl font-black italic leading-none"
                style={{
                  WebkitTextStroke: '2.5px #00e676',
                  color: 'rgba(13, 15, 16, 0.55)',
                }}
              >
                {ev.rank}
              </span>
              <EventStatusBadges badges={ev.statusBadges ?? (ev.ended ? [{ label: 'Đã kết thúc', tone: 'ended' }] : [])} />
              {!ev.statusBadges?.length && !ev.ended && ev.badge && <Badge className="absolute right-2 top-2">{ev.badge}</Badge>}
            </div>

            {/* content */}
            <div className="flex min-w-0 flex-1 flex-col justify-center gap-1.5 p-4">
              <h3 className="line-clamp-2 text-[15px] font-semibold leading-snug text-white transition group-hover:text-brand">
                {ev.title}
              </h3>
              <EventPrice price={ev.price} currency={ev.currency} />
              <p className="flex items-center gap-1.5 whitespace-nowrap text-xs text-muted">
                <CalendarDays className="h-3.5 w-3.5 text-brand" />
                {ev.date}
              </p>
            </div>
          </Link>
        ))}
      </div>
    </section>
  )
}