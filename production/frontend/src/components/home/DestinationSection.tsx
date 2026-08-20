import { MapPin } from 'lucide-react'
import { destinations } from '../../data/mockData'
import SectionHeader from '../common/SectionHeader'

/** "Điểm đến thú vị" — large city cards with dark gradient overlay */
export default function DestinationSection() {
  return (
    <section className="mx-auto w-full max-w-page px-4 pt-10 sm:pt-12">
      <SectionHeader title="Điểm đến thú vị" showMore />
      <div className="grid grid-cols-1 gap-4 sm:grid-cols-2 lg:grid-cols-4">
        {destinations.map((dest) => (
          <a
            key={dest.id}
            href="#"
            className="group relative block aspect-[4/3] overflow-hidden rounded-2xl lg:aspect-[3/4]"
          >
            <img
              src={dest.image}
              alt={dest.name}
              loading="lazy"
              className="absolute inset-0 h-full w-full object-cover transition duration-500 group-hover:scale-105"
            />
            <div className="absolute inset-0 bg-gradient-to-t from-black/85 via-black/20 to-transparent" />
            <div className="absolute bottom-4 left-4 flex items-center gap-1.5">
              <MapPin className="h-4 w-4 text-brand" />
              <h3 className="text-lg font-bold text-white drop-shadow sm:text-xl">
                {dest.name}
              </h3>
            </div>
          </a>
        ))}
      </div>
    </section>
  )
}
