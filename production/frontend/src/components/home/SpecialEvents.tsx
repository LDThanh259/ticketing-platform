import { EventStatusBadges } from '../common/EventStatusBadges'
import { CalendarDays, Timer } from 'lucide-react'
import { Link } from 'react-router-dom'
import type { SpecialEvent } from '../../types'
import SectionHeader from '../common/SectionHeader'
import CarouselRow from '../common/CarouselRow'
import { imageSrcSet } from '../../catalog/catalogUtils'

interface SpecialEventsProps {
  events: SpecialEvent[]
  moreHref?: string
}

/** "Sự kiện đặc biệt" — vertical 3:4 poster carousel with a countdown card */
export default function SpecialEvents({ events, moreHref = '/catalog?featured=true' }: SpecialEventsProps) {
  if (events.length === 0) return null

  return (
    <section className="mx-auto w-full max-w-page px-4 pt-10 sm:pt-12">
      <SectionHeader title="Sự kiện đặc biệt" showMore moreHref={moreHref} />
      <CarouselRow
        slidesPerView={2}
        spaceBetween={16}
        breakpoints={{ 640: { slidesPerView: 3 }, 1024: { slidesPerView: 4 } }}
        loop
        showArrows
        showPagination
      >
        {events.map((ev) =>
          ev.isCountdown ? (
            /* -------- countdown card -------- */
            <div
              key={ev.id}
              className="flex aspect-[3/4] flex-col items-center justify-center gap-4 rounded-2xl bg-gradient-to-b from-brand-deep to-brand-header p-6 text-center"
            >
              <span className="grid h-12 w-12 place-items-center rounded-full bg-white/15">
                <Timer className="h-6 w-6 text-white" />
              </span>
              <p className="text-[11px] font-bold uppercase tracking-widest text-white/70">
                Đang diễn ra
              </p>
              <p className="text-2xl font-black leading-tight text-white">
                {ev.date}
              </p>
              <button className="mt-2 rounded-full bg-white px-5 py-2 text-sm font-bold text-black transition hover:bg-brand">
                Xem lịch
              </button>
            </div>
          ) : (
            /* -------- poster card -------- */
            <Link
              key={ev.id}
              to={`/event/${ev.id}`}
              className="group relative block aspect-[3/4] overflow-hidden rounded-2xl"
            >
              <img
                src={ev.image}
                srcSet={imageSrcSet(ev.image)}
                sizes="(min-width: 1024px) 20vw, (min-width: 640px) 33vw, 50vw"
                alt={ev.title}
                loading="lazy"
                decoding="async"
                width={450}
                height={600}
                className="absolute inset-0 h-full w-full object-cover transition duration-500 group-hover:scale-105"
              />
              <EventStatusBadges badges={ev.statusBadges} />
              <div className="absolute inset-0 bg-gradient-to-t from-black/85 via-black/10 to-transparent" />
              <div className="absolute inset-x-0 bottom-0 p-4">
                <p className="mb-1.5 flex items-center gap-1 text-xs font-semibold text-brand">
                  <CalendarDays className="h-3.5 w-3.5" />
                  {ev.date}
                </p>
                <h3 className="text-base font-bold leading-snug text-white sm:text-lg">
                  {ev.title}
                </h3>
              </div>
            </Link>
          ),
        )}
      </CarouselRow>
    </section>
  )
}
