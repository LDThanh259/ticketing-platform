import { BadgeCheck } from 'lucide-react'
import { featuredStars } from '../../data/mockData'
import SectionHeader from '../common/SectionHeader'
import CarouselRow from '../common/CarouselRow'

/** ⭐ Featured Stars — horizontal row of verified artist avatars */
export default function FeaturedStars() {
  return (
    <section className="mx-auto w-full max-w-page px-4 pt-10 sm:pt-12">
      <SectionHeader title={<span>⭐ Featured Stars</span>} showMore />
      <CarouselRow
        slidesPerView="auto"
        spaceBetween={20}
        showPagination={false}
        showArrows
        navPosition="right"
        loop={false}
        className="pr-12"
        slideClassName="!w-auto"
      >
        {featuredStars.map((star) => (
          <a
            key={star.id}
            href="#"
            className="group flex w-[104px] flex-col items-center gap-2.5 text-center sm:w-[120px]"
          >
            <div className="relative">
              <img
                src={star.image}
                alt={star.name}
                loading="lazy"
                className="h-[92px] w-[92px] rounded-full object-cover ring-2 ring-brand/80 ring-offset-2 ring-offset-base transition duration-300 group-hover:ring-brand sm:h-[104px] sm:w-[104px]"
              />
              {star.verified && (
                <span className="absolute -bottom-1 -right-1 grid h-6 w-6 place-items-center rounded-full bg-sky-500 shadow">
                  <BadgeCheck className="h-5 w-5 fill-sky-500 text-white" />
                </span>
              )}
            </div>
            <p className="line-clamp-1 text-sm font-semibold text-white/90 transition group-hover:text-brand">
              {star.name}
            </p>
          </a>
        ))}
      </CarouselRow>
    </section>
  )
}
