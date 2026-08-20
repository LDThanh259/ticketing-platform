import { Lightbulb, Map, Music, SearchX, Theater, Trophy } from 'lucide-react'
import type { Event } from '../types'
import HeroBanner from '../components/home/HeroBanner'
import FeaturedStars from '../components/home/FeaturedStars'
import SpecialEvents from '../components/home/SpecialEvents'
import TrendingEvents from '../components/home/TrendingEvents'
import WeekendEvents from '../components/home/WeekendEvents'
import ResaleTicket from '../components/home/ResaleTicket'
import EventSection from '../components/home/EventSection'
import DestinationSection from '../components/home/DestinationSection'
import PromoBanner from '../components/common/PromoBanner'
import {
  artEvents,
  monthEvents,
  musicEvents,
  promoBanners,
  resaleEvents,
  sportEvents,
  travelEvents,
  trendingEvents,
  weekendEvents,
  workshopEvents,
} from '../data/mockData'

interface HomePageProps {
  /** live search query from the header; filters the event grids */
  searchQuery?: string
  /** kept for compatibility with the app shell (create-event handled in Header) */
  onCreateEvent?: () => void
}

/**
 * Homepage — renders all Ticketbox-style sections in order.
 * Supports live search filtering across the event grids.
 */
export function HomePage(props: HomePageProps) {
  const searchQuery = props.searchQuery ?? ''
  const q = searchQuery.trim().toLowerCase()

  const match = (event: Event) =>
    !q || `${event.title} ${event.location ?? ''}`.toLowerCase().includes(q)

  const music = musicEvents.filter(match)
  const art = artEvents.filter(match)
  const workshop = workshopEvents.filter(match)
  const travel = travelEvents.filter(match)
  const sport = sportEvents.filter(match)
  const totalResults =
    music.length +
    art.length +
    workshop.length +
    travel.length +
    sport.length

  const trendingCount = trendingEvents.filter(match).length
  const weekendCount = weekendEvents.filter(match).length
  const monthCount = monthEvents.filter(match).length
  const resaleCount = resaleEvents.filter(match).length

  const [grab, hdbank, vib] = promoBanners

  return (
    <div className="min-h-full bg-base">
      {/* search result banner */}
      {q !== '' && (
        <div className="mx-auto w-full max-w-page px-4 pt-6">
          {totalResults > 0 ? (
            <p className="text-sm text-muted">
              Tìm thấy{' '}
              <span className="font-bold text-brand">{totalResults}</span> sự
              kiện cho “{searchQuery.trim()}”
            </p>
          ) : (
            <div className="flex flex-col items-center gap-3 rounded-2xl bg-base-card px-6 py-14 text-center">
              <SearchX className="h-10 w-10 text-muted" />
              <p className="text-lg font-bold text-white">
                Không tìm thấy sự kiện phù hợp
              </p>
              <p className="text-sm text-muted">
                Thử tìm kiếm với từ khoá khác nhé!
              </p>
            </div>
          )}
        </div>
      )}

      <HeroBanner />
      <FeaturedStars />
      <SpecialEvents />

      {(q === '' || trendingCount > 0) && <TrendingEvents filter={match} />}
      {(q === '' || weekendCount > 0 || monthCount > 0) && (
        <WeekendEvents filter={match} />
      )}
      {(q === '' || resaleCount > 0) && <ResaleTicket filter={match} />}

      {/* Grab banner */}
      <div className="pt-10 sm:pt-12">
        <PromoBanner {...grab} />
      </div>

      {music.length > 0 && (
        <EventSection
          id="music"
          title={
            <span className="flex items-center gap-2.5">
              <Music className="h-6 w-6 text-brand" />
              Nhạc sống
            </span>
          }
          events={music}
        />
      )}

      {/* HDBank banner */}
      <div className="pt-10 sm:pt-12">
        <PromoBanner {...hdbank} darkText />
      </div>

      {art.length > 0 && (
        <EventSection
          id="art"
          title={
            <span className="flex items-center gap-2.5">
              <Theater className="h-6 w-6 text-brand" />
              Sân khấu & Nghệ thuật
            </span>
          }
          events={art}
        />
      )}

      {/* VIB banner */}
      <div className="pt-10 sm:pt-12">
        <PromoBanner {...vib} />
      </div>

      {workshop.length > 0 && (
        <EventSection
          id="workshop"
          title={
            <span className="flex items-center gap-2.5">
              <Lightbulb className="h-6 w-6 text-brand" />
              Hội thảo & Workshop
            </span>
          }
          events={workshop}
        />
      )}

      {travel.length > 0 && (
        <EventSection
          id="travel"
          title={
            <span className="flex items-center gap-2.5">
              <Map className="h-6 w-6 text-brand" />
              Tham quan & Trải nghiệm
            </span>
          }
          events={travel}
        />
      )}

      {sport.length > 0 && (
        <EventSection
          id="sport"
          title={
            <span className="flex items-center gap-2.5">
              <Trophy className="h-6 w-6 text-brand" />
              Thể thao & Thể loại khác
            </span>
          }
          events={sport}
        />
      )}

      <DestinationSection />
    </div>
  )
}
