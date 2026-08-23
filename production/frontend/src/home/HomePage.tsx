import { useEffect, useState } from 'react'
import { Lightbulb, Map, Music, SearchX, Theater, Trophy } from 'lucide-react'
import { useSearchParams } from 'react-router-dom'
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
  artEvents as mockArt,
  monthEvents as mockMonth,
  musicEvents as mockMusic,
  promoBanners,
  resaleEvents as mockResale,
  sportEvents as mockSport,
  travelEvents as mockTravel,
  trendingEvents as mockTrending,
  weekendEvents as mockWeekend,
  workshopEvents as mockWorkshop,
} from '../data/mockData'
import { fetchHomeApiEvents } from './homeApi'

/** Merge API events (prepended) with mock fallbacks, dedup by id */
function merge(api: Event[], mock: Event[]): Event[] {
  const seen = new Set<string>(api.map((e) => e.id))
  const rest = mock.filter((e) => !seen.has(e.id))
  return [...api, ...rest]
}

/**
 * Homepage — renders all Ticketbox-style sections in order.
 * Loads real events from the Catalog API and prepends them to the mock
 * fallback lists, so API data is always shown first. Reads the search query
 * from ?q= so it survives reload.
 */
export function HomePage() {
  const [searchParams] = useSearchParams()
  const [api, setApi] = useState<{
    music: Event[]
    art: Event[]
    workshop: Event[]
    travel: Event[]
    sport: Event[]
    trending: Event[]
    weekend: Event[]
    month: Event[]
  } | null>(null)

  useEffect(() => {
    let cancelled = false
    fetchHomeApiEvents().then((result) => {
      if (cancelled) return
      setApi({
        music: result.musicEvents,
        art: result.artEvents,
        workshop: result.workshopEvents,
        travel: result.travelEvents,
        sport: result.sportEvents,
        trending: result.trendingEvents,
        weekend: result.weekendEvents,
        month: result.monthEvents,
      })
    })
    return () => {
      cancelled = true
    }
  }, [])

  const q = (searchParams.get('q') ?? '').trim().toLowerCase()

  const match = (event: Event) =>
    !q || `${event.title} ${event.location ?? ''}`.toLowerCase().includes(q)

  // Merge: API events first, mock fallbacks after (dedup by id)
  const music = merge(api?.music ?? [], mockMusic).filter(match)
  const art = merge(api?.art ?? [], mockArt).filter(match)
  const workshop = merge(api?.workshop ?? [], mockWorkshop).filter(match)
  const travel = merge(api?.travel ?? [], mockTravel).filter(match)
  const sport = merge(api?.sport ?? [], mockSport).filter(match)
  const trending = merge(api?.trending ?? [], mockTrending)
  const weekend = merge(api?.weekend ?? [], mockWeekend)
  const month = merge(api?.month ?? [], mockMonth)

  const totalResults = music.length + art.length + workshop.length + travel.length + sport.length

  const trendingCount = trending.filter(match).length
  const weekendCount = weekend.filter(match).length
  const monthCount = month.filter(match).length
  const resaleCount = mockResale.filter(match).length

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
              kiện cho &ldquo;{searchParams.get('q')}&rdquo;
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

      {(q === '' || trendingCount > 0) && <TrendingEvents filter={match} events={trending} />}
      {(q === '' || weekendCount > 0 || monthCount > 0) && (
        <WeekendEvents filter={match} weekend={weekend} month={month} />
      )}
      {(q === '' || resaleCount > 0) && <ResaleTicket filter={match} events={mockResale} />}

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
