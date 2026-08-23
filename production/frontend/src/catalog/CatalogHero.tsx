import { CalendarDays, MapPin } from 'lucide-react';
import type { CatalogDisplayEvent } from './catalogUtils';

interface CatalogHeroProps {
  featured: CatalogDisplayEvent[];
  onSelect: (event: CatalogDisplayEvent) => void;
}

/**
 * Catalog hero — Ticketbox-style big banner showing the first featured event
 * with gradient overlay + quick facts (date, venue) and a CTA.
 */
export default function CatalogHero({ featured, onSelect }: CatalogHeroProps) {
  const hero = featured[0];

  if (!hero) {
    return (
      <section className="mx-auto w-full max-w-page px-4 pt-5 sm:pt-6">
        <div className="relative flex aspect-[16/7] min-h-[280px] items-end overflow-hidden rounded-2xl bg-surface">
          <div className="p-6 sm:p-10">
            <p className="text-sm text-muted">Khám phá sự kiện hấp dẫn</p>
            <h2 className="mt-2 max-w-xl text-2xl font-black text-ink sm:text-4xl">
              Sự kiện đang được cập nhật
            </h2>
          </div>
        </div>
      </section>
    );
  }

  return (
    <section className="mx-auto w-full max-w-page px-4 pt-5 sm:pt-6">
      <div
        className="group relative aspect-[16/7] min-h-[300px] cursor-pointer overflow-hidden rounded-2xl"
        onClick={() => onSelect(hero)}
        role="button"
        tabIndex={0}
        onKeyDown={(e) => {
          if (e.key === 'Enter' || e.key === ' ') {
            e.preventDefault();
            onSelect(hero);
          }
        }}
      >
        <img
          src={hero.image}
          alt={hero.title}
          className="absolute inset-0 h-full w-full object-cover transition duration-700 group-hover:scale-105"
        />
        <div className="absolute inset-0 bg-gradient-to-t from-black/90 via-black/40 to-black/10" />

        <div className="absolute inset-0 flex flex-col justify-end p-5 sm:p-8">
          <span className="w-fit rounded-full bg-accent px-3 py-1 text-[11px] font-black uppercase tracking-wide text-black">
            {hero.category}
          </span>
          <h2 className="mt-3 max-w-2xl text-2xl font-black leading-tight text-white drop-shadow sm:text-4xl">
            {hero.title}
          </h2>
          <div className="mt-3 flex flex-wrap items-center gap-x-5 gap-y-2 text-sm font-medium text-white/90">
            <span className="flex items-center gap-1.5">
              <CalendarDays className="h-4 w-4 text-accent" />
              {hero.dateLabel}
            </span>
            <span className="flex items-center gap-1.5">
              <MapPin className="h-4 w-4 text-accent" />
              {hero.location}
            </span>
          </div>
          <button className="mt-5 inline-flex w-fit items-center gap-2 rounded-full bg-accent px-6 py-2.5 text-sm font-bold text-black transition hover:bg-accent-600 hover:shadow-glow">
            Xem chi tiết & mua vé
          </button>
        </div>
      </div>
    </section>
  );
}
