import { useRef } from 'react'
import type { ReactNode } from 'react'
import { Swiper, SwiperSlide } from 'swiper/react'
import type { Swiper as SwiperClass } from 'swiper'
import { Autoplay, Navigation, Pagination } from 'swiper/modules'
import { ChevronLeft, ChevronRight } from 'lucide-react'
import 'swiper/css'
import 'swiper/css/navigation'
import 'swiper/css/pagination'

interface CarouselRowProps {
  children: ReactNode
  spaceBetween?: number
  slidesPerView?: number | 'auto'
  breakpoints?: Record<number, { slidesPerView: number | 'auto' }>
  showArrows?: boolean
  showPagination?: boolean
  loop?: boolean
  autoplay?: boolean
  autoplayDelay?: number
  slideClassName?: string
  className?: string
  /** extra classes for the prev/next buttons container */
  navClassName?: string
  /** 'both' shows prev+next arrows; 'right' shows a single next arrow (e.g. Featured Stars) */
  navPosition?: 'both' | 'right'
}

/**
 * Shared Swiper wrapper used by Hero Banner, Featured Stars
 * and Special Events carousels. Children are treated as slide contents.
 */
export default function CarouselRow({
  children,
  spaceBetween = 16,
  slidesPerView = 1,
  breakpoints,
  showArrows = true,
  showPagination = true,
  loop = true,
  autoplay = false,
  autoplayDelay = 4000,
  slideClassName = '',
  className = '',
  navClassName = '',
  navPosition = 'both',
}: CarouselRowProps) {
  const swiperRef = useRef<SwiperClass | null>(null)

  return (
    <div className={`relative ${className}`}>
      <Swiper
        modules={[Navigation, Pagination, Autoplay]}
        spaceBetween={spaceBetween}
        slidesPerView={slidesPerView}
        breakpoints={breakpoints}
        loop={loop}
        autoplay={
          autoplay
            ? { delay: autoplayDelay, disableOnInteraction: false, pauseOnMouseEnter: true }
            : false
        }
        pagination={showPagination ? { clickable: true } : false}
        onSwiper={(swiper) => {
          swiperRef.current = swiper
        }}
      >
        {Array.isArray(children)
          ? children.map((child, i) => (
              <SwiperSlide key={i} className={slideClassName}>
                {child}
              </SwiperSlide>
            ))
          : children}
      </Swiper>

      {showArrows && navPosition === 'both' && (
        <div className={`pointer-events-none absolute inset-y-0 z-10 flex w-full items-center justify-between ${navClassName}`}>
          <button
            aria-label="Trước"
            onClick={() => swiperRef.current?.slidePrev()}
            className="pointer-events-auto -ml-2 grid h-9 w-9 place-items-center rounded-full border border-white/10 bg-black/45 text-white/80 backdrop-blur transition hover:bg-brand hover:text-black sm:-ml-4"
          >
            <ChevronLeft className="h-5 w-5" />
          </button>
          <button
            aria-label="Sau"
            onClick={() => swiperRef.current?.slideNext()}
            className="pointer-events-auto -mr-2 grid h-9 w-9 place-items-center rounded-full border border-white/10 bg-black/45 text-white/80 backdrop-blur transition hover:bg-brand hover:text-black sm:-mr-4"
          >
            <ChevronRight className="h-5 w-5" />
          </button>
        </div>
      )}

      {showArrows && navPosition === 'right' && (
        <button
          aria-label="Sau"
          onClick={() => swiperRef.current?.slideNext()}
          className={`absolute right-0 top-1/2 z-10 grid h-9 w-9 -translate-y-1/2 place-items-center rounded-full border border-white/10 bg-black/45 text-white/80 backdrop-blur transition hover:bg-brand hover:text-black ${navClassName}`}
        >
          <ChevronRight className="h-5 w-5" />
        </button>
      )}
    </div>
  )
}
