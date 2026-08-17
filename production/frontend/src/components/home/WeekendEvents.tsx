import { useState } from 'react'
import type { Event } from '../../types'
import { monthEvents, weekendEvents } from '../../data/mockData'
import EventCard from '../common/EventCard'
import SectionHeader from '../common/SectionHeader'

const TABS = ['Cuối tuần này', 'Tháng này']

interface WeekendEventsProps {
  /** optional filter applied to both tab lists (search) */
  filter?: (event: Event) => boolean
}

/** "Cuối tuần này / Tháng này" — tab switcher + 4-column event grid */
export default function WeekendEvents({ filter }: WeekendEventsProps) {
  const [activeTab, setActiveTab] = useState(TABS[0])
  const source = activeTab === TABS[0] ? weekendEvents : monthEvents
  const events = filter ? source.filter(filter) : source

  return (
    <section className="mx-auto w-full max-w-page px-4 pt-10 sm:pt-12">
      <SectionHeader
        title="Sự kiện cuối tuần"
        showMore
        tabs={TABS}
        activeTab={activeTab}
        onTabChange={setActiveTab}
      />
      <div className="grid grid-cols-1 gap-4 sm:grid-cols-2 lg:grid-cols-4">
        {events.map((ev) => (
          <EventCard key={ev.id} {...ev} />
        ))}
      </div>
    </section>
  )
}
