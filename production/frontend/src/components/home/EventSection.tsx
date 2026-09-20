import type { ReactNode } from 'react'
import type { Event } from '../../types'
import EventCard from '../common/EventCard'
import SectionHeader from '../common/SectionHeader'

interface EventSectionProps {
  /** section id for anchor navigation */
  id?: string
  title: ReactNode
  events: Event[]
  showMore?: boolean
  moreHref?: string
}

/**
 * Reusable event section used by Nhạc sống, Sân khấu & Nghệ thuật,
 * Hội thảo & Workshop, Tham quan & Trải nghiệm, Thể thao & Thể loại khác.
 */
export default function EventSection({
  id,
  title,
  events,
  showMore = true,
  moreHref = '/catalog',
}: EventSectionProps) {
  return (
    <section id={id} className="mx-auto w-full max-w-page px-4 pt-10 sm:pt-12">
      <SectionHeader title={title} showMore={showMore} moreHref={moreHref} />
      <div className="grid grid-cols-1 gap-4 sm:grid-cols-2 lg:grid-cols-4">
        {events.map((ev) => (
          <EventCard key={ev.id} {...ev} />
        ))}
      </div>
    </section>
  )
}
