import { ArrowRight, BadgePercent } from 'lucide-react'
import type { Event } from '../../types'
import EventCard from '../common/EventCard'

interface ResaleTicketProps {
  /** optional filter applied to the resale list (search) */
  filter?: (event: Event) => boolean
  /** resale list — API events first, mock fallback after */
  events: Event[]
}

/** Resale Ticket — green gradient panel with mascot + 2 resale event cards */
export default function ResaleTicket({ filter, events }: ResaleTicketProps) {
  const list = filter ? events.filter(filter) : events
  return (
    <section id="resale" className="mx-auto w-full max-w-page px-4 pt-10 sm:pt-12">
      <div className="relative overflow-hidden rounded-3xl bg-gradient-to-r from-brand-header via-[#0f5c3d] to-brand-deep p-6 sm:p-10">
        {/* decorative blobs */}
        <div
          aria-hidden
          className="pointer-events-none absolute -right-24 -top-24 h-72 w-72 rounded-full bg-brand/20 blur-3xl"
        />

        <div className="relative flex flex-col gap-8 lg:flex-row lg:items-center lg:justify-between">
          {/* left: mascot + intro */}
          <div className="flex items-center gap-5 lg:max-w-sm">
            <div className="grid h-24 w-24 shrink-0 place-items-center rounded-3xl bg-white/10 text-6xl shadow-xl backdrop-blur-sm">
              🐱
            </div>
            <div>
              <p className="mb-1 flex items-center gap-1.5 text-xs font-bold uppercase tracking-widest text-brand">
                <BadgePercent className="h-4 w-4" />
                Resale Ticket
              </p>
              <h3 className="text-2xl font-black text-white sm:text-3xl">
                Vé bán lại
              </h3>
              <p className="mt-2 text-sm text-white/70">
                Mua lại vé từ người bán khác với giá tốt, được Ticketbox bảo
                chứng.
              </p>
              <a
                href="#"
                className="mt-4 inline-flex items-center gap-1.5 text-sm font-bold text-white transition hover:text-brand"
              >
                Xem tất cả vé bán lại
                <ArrowRight className="h-4 w-4" />
              </a>
            </div>
          </div>

          {/* right: resale event cards */}
          <div className="grid flex-1 grid-cols-1 gap-4 sm:grid-cols-2 lg:max-w-2xl">
            {list.map((ev) => (
              <EventCard key={ev.id} {...ev} />
            ))}
          </div>
        </div>
      </div>
    </section>
  )
}