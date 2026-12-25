import { EventStatusBadges } from '../common/EventStatusBadges'
import { CalendarDays, ChevronRight, MapPin } from 'lucide-react'
import { Link } from 'react-router-dom'
import type { HeroBanner as HeroBannerItem } from '../../types'
import CarouselRow from '../common/CarouselRow'
import { imageSrcSet } from '../../catalog/catalogUtils'

interface HeroBannerProps {
  banners: HeroBannerItem[]
}

/** Large hero carousel — 2 banners side by side on desktop, 1 on smaller screens */
export default function HeroBanner({ banners }: HeroBannerProps) {
  if (banners.length === 0) return null

  return (
    <section className="mx-auto w-full max-w-page px-4 pt-5 sm:pt-6">
      <CarouselRow
        spaceBetween={16}
        slidesPerView={1}
        breakpoints={{ 1024: { slidesPerView: 2 } }}
        loop
        autoplayDelay={5000}
        showArrows
        showPagination
        navClassName="hidden md:flex"
      >
        {banners.map((banner, index) => (
          <div
            key={banner.id}
            className="group relative aspect-[16/10] overflow-hidden rounded-2xl sm:aspect-[16/9]"
          >
            <img
              src={banner.image}
              srcSet={imageSrcSet(banner.image)}
              sizes="(min-width: 1024px) 50vw, 100vw"
              alt={banner.title}
              width={960}
              height={540}
              loading={index < 2 ? 'eager' : 'lazy'}
              {...{ fetchpriority: index === 0 ? 'high' : index > 1 ? 'low' : 'auto' }}
              decoding="async"
              className="absolute inset-0 h-full w-full object-cover transition duration-700 group-hover:scale-105"
            />
            <EventStatusBadges badges={banner.statusBadges} />
            {/* dark gradient overlay */}
            <div className="absolute inset-0 bg-gradient-to-t from-black/85 via-black/25 to-black/10" />

            <div className="absolute inset-0 flex flex-col justify-end p-5 sm:p-6">
              <h3 className="max-w-md text-2xl font-black leading-tight text-white drop-shadow sm:text-3xl">
                {banner.title}
              </h3>
              <div className="mt-2 flex flex-wrap items-center gap-x-4 gap-y-1 text-xs font-medium text-white/85 sm:text-sm">
                <span className="flex items-center gap-1.5">
                  <CalendarDays className="h-4 w-4 text-brand" />
                  {banner.date}
                </span>
                <span className="flex items-center gap-1.5">
                  <MapPin className="h-4 w-4 text-brand" />
                  {banner.location}
                </span>
              </div>

              <div className="mt-4 flex items-center justify-between gap-3">
                <Link
                  to={`/event/${banner.id}`}
                  className="inline-flex items-center gap-1.5 rounded-full border border-white/40 bg-black/35 px-4 py-2 text-sm font-semibold text-white backdrop-blur transition hover:border-brand hover:bg-brand hover:text-black"
                >
                  Xem chi tiết
                  <ChevronRight className="h-4 w-4" />
                </Link>
              </div>
            </div>
          </div>
        ))}
      </CarouselRow>
    </section>
  )
}
