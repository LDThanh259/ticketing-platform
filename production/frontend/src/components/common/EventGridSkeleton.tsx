import { useEffect, useRef, useState, type HTMLAttributes, type ReactNode } from 'react';
import { HOME_PREVIEW_SIZE, HOME_TRENDING_SIZE } from '../../home/homeSections';
import { EVENT_CATEGORIES } from '../../shared/eventCategories';
import SectionHeader from './SectionHeader';
import './event-grid-skeleton.css';

const EMPTY_IMAGE = 'data:image/gif;base64,R0lGODlhAQABAAD/ACwAAAAAAQABAAACADs=';

type HomeSectionSkeletonKind = 'hero' | 'special' | 'trending' | 'weekend' | 'grid';

function SkeletonLine({ className = '' }: { className?: string }) {
  return <span className={`event-skeleton__line ${className}`} />;
}

function SkeletonImage({
  className = '',
  width = 640,
  height = 360,
}: {
  className?: string;
  width?: number;
  height?: number;
}) {
  return (
    <img
      className={`event-skeleton__image ${className}`}
      src={EMPTY_IMAGE}
      alt=""
      width={width}
      height={height}
    />
  );
}

function SkeletonEventCard({ catalog = false }: { catalog?: boolean }) {
  return (
    <article
      className={`event-skeleton__event-card ${catalog ? 'event-skeleton__event-card--catalog' : ''}`}
    >
      <SkeletonImage
        className={catalog ? 'event-skeleton__image--catalog' : 'event-skeleton__image--home'}
      />
      {catalog ? (
        <div className="event-skeleton__event-copy">
          <h3 className="event-skeleton__title">
            <SkeletonLine />
            <SkeletonLine className="event-skeleton__line--short" />
          </h3>
          <p className="event-skeleton__meta">
            <SkeletonLine className="event-skeleton__line--medium" />
          </p>
          <p className="event-skeleton__meta">
            <SkeletonLine className="event-skeleton__line--small" />
          </p>
        </div>
      ) : (
        <HomeCardCopy />
      )}
    </article>
  );
}

function HomeCardCopy({ trending = false }: { trending?: boolean }) {
  return (
    <div
      className={`event-skeleton__home-copy flex min-w-0 flex-1 flex-col gap-1.5 ${trending ? 'justify-center p-4' : 'p-3.5'}`}
    >
      <h3 className="text-[15px] leading-snug">
        <SkeletonLine />
      </h3>
      <p className="text-sm">
        <SkeletonLine className="event-skeleton__line--medium" />
      </p>
      <div className={trending ? '' : 'mt-auto flex flex-col gap-1 pt-1'}>
        <p className="text-xs">
          <SkeletonLine className="event-skeleton__line--small" />
        </p>
        {!trending && (
          <p className="text-xs">
            <SkeletonLine className="event-skeleton__line--medium" />
          </p>
        )}
      </div>
    </div>
  );
}

function SkeletonPosterCard() {
  return (
    <article className="event-skeleton__poster">
      <SkeletonImage className="event-skeleton__image--poster" width={450} height={600} />
      <div className="event-skeleton__poster-copy">
        <p>
          <SkeletonLine className="event-skeleton__line--medium" />
        </p>
        <h3>
          <SkeletonLine />
          <SkeletonLine className="event-skeleton__line--short" />
        </h3>
      </div>
    </article>
  );
}

function SkeletonSectionHeading({
  children,
  width = 'event-skeleton__line--heading',
}: {
  children: string;
  width?: string;
}) {
  return (
    <h2 className="event-skeleton__section-title">
      {children}
      <SkeletonLine className={width} />
    </h2>
  );
}

function SkeletonCategoryHeading({ title }: { title: string }) {
  return (
    <div className="event-skeleton__shimmer-target relative mb-5 grid items-center">
      <SectionHeader
        title={
          <span className="flex items-center gap-2.5">
            <span aria-hidden="true" className="h-6 w-6 shrink-0" />
            {title}
          </span>
        }
        className="invisible !mb-0"
      />
      <SkeletonLine className="event-skeleton__line--heading absolute" />
    </div>
  );
}

function SkeletonHero() {
  return (
    <section className="event-skeleton__hero-grid" aria-label="Sự kiện nổi bật">
      {[0, 1].map((item) => (
        <article key={item} className="event-skeleton__hero-card">
          <SkeletonImage className="event-skeleton__image--hero" width={960} height={540} />
          <div className="event-skeleton__hero-copy">
            <h2>
              <SkeletonLine />
              <SkeletonLine className="event-skeleton__line--short" />
            </h2>
            <p>
              <SkeletonLine className="event-skeleton__line--medium" />
            </p>
          </div>
        </article>
      ))}
    </section>
  );
}

function SkeletonSectionContent({
  kind,
  title,
}: {
  kind: Exclude<HomeSectionSkeletonKind, 'hero'>;
  title: string;
}) {
  if (kind === 'special') {
    return (
      <>
        <SkeletonSectionHeading>{title}</SkeletonSectionHeading>
        <div className="event-skeleton__poster-grid">
          {Array.from({ length: 4 }, (_, index) => (
            <SkeletonPosterCard key={index} />
          ))}
        </div>
      </>
    );
  }

  if (kind === 'trending') {
    return (
      <>
        <SkeletonSectionHeading>{title}</SkeletonSectionHeading>
        <div className="event-skeleton__trending-grid">
          {Array.from({ length: HOME_TRENDING_SIZE }, (_, index) => (
            <article key={index} className="event-skeleton__trending-card">
              <div className="relative w-2/5 shrink-0 sm:w-[220px]">
                <SkeletonImage
                  className="event-skeleton__image--trending"
                  width={440}
                  height={330}
                />
              </div>
              <HomeCardCopy trending />
            </article>
          ))}
        </div>
      </>
    );
  }

  return (
    <>
      {kind === 'weekend' ? (
        <div className="event-skeleton__shimmer-target relative mb-5 grid items-center">
          <SectionHeader title={title} tabs={['Cuối tuần này']} className="invisible !mb-0" />
          <SkeletonLine className="event-skeleton__line--heading absolute" />
        </div>
      ) : kind === 'grid' ? (
        <SkeletonCategoryHeading title={title} />
      ) : (
        <SkeletonSectionHeading>{title}</SkeletonSectionHeading>
      )}
      <div className="event-skeleton__home-grid">
        {Array.from({ length: HOME_PREVIEW_SIZE }, (_, index) => (
          <SkeletonEventCard key={index} />
        ))}
      </div>
    </>
  );
}

function SkeletonFrame({ children, className = '' }: { children: ReactNode; className?: string }) {
  const frameRef = useRef<HTMLDivElement>(null);

  useEffect(() => {
    const frame = frameRef.current;
    if (!frame || typeof IntersectionObserver === 'undefined') return;

    const observer = new IntersectionObserver(
      (entries) => {
        for (const entry of entries) {
          entry.target.classList.toggle('event-skeleton__shimmer-near', entry.isIntersecting);
        }
      },
      { rootMargin: '120px 0px' }
    );

    frame
      .querySelectorAll(
        '.event-skeleton__shimmer-target, .event-skeleton__section-title, .event-skeleton__catalog-heading, .event-skeleton__hero-card, .event-skeleton__poster, .event-skeleton__trending-card, .event-skeleton__event-card'
      )
      .forEach((element) => {
        observer.observe(element);
      });
    return () => observer.disconnect();
  }, []);

  return (
    <div
      ref={frameRef}
      {...({ inert: '' } as HTMLAttributes<HTMLDivElement> & { inert: string })}
      className={`event-skeleton ${className}`}
      aria-busy="true"
      aria-hidden="true"
    >
      {children}
    </div>
  );
}

function CatalogSkeleton({ pageSize }: { pageSize: number }) {
  return (
    <section className="event-skeleton__catalog" aria-label="Kết quả sự kiện">
      <h2 className="event-skeleton__catalog-heading">
        <SkeletonLine className="event-skeleton__line--catalog-heading" />
      </h2>
      <div className="event-skeleton__catalog-grid">
        {Array.from({ length: pageSize }, (_, index) => (
          <SkeletonEventCard key={index} catalog />
        ))}
      </div>
    </section>
  );
}

/** Content-shaped loading placeholders for the public event grid and home page. */
export function EventGridSkeleton(props: { hero: true } | { hero?: false; pageSize: number }) {
  return (
    <SkeletonFrame>
      {props.hero ? <HomePageSkeletonContent /> : <CatalogSkeleton pageSize={props.pageSize} />}
    </SkeletonFrame>
  );
}

/** Keep a single live region mounted while loading and when results arrive. */
export function EventLoadingStatus({ loading, result }: { loading: boolean; result?: string }) {
  const [message, setMessage] = useState('');
  const lastMessage = useRef('');

  useEffect(() => {
    if (!loading) {
      setMessage('');
      return;
    }

    const timer = window.setTimeout(() => {
      let nextMessage = 'Đang tải sự kiện...';
      if (nextMessage === lastMessage.current) nextMessage += '\u00a0';
      lastMessage.current = nextMessage;
      setMessage(nextMessage);
    }, 100);

    return () => window.clearTimeout(timer);
  }, [loading]);

  return (
    <span className={loading || !result ? 'sr-only' : undefined} role="status">
      {loading ? message : result}
    </span>
  );
}

function HomePageSkeletonContent() {
  return (
    <div className="event-skeleton__home-page">
      <SkeletonHero />
      <section className="event-skeleton__home-section">
        <SkeletonSectionContent kind="special" title="Sự kiện đặc biệt" />
      </section>
      <section className="event-skeleton__home-section">
        <SkeletonSectionContent kind="trending" title="Sự kiện xu hướng" />
      </section>
      <section className="event-skeleton__home-section">
        <SkeletonSectionContent kind="weekend" title="Sự kiện cuối tuần" />
      </section>
      {EVENT_CATEGORIES.map((category) => (
        <section key={category.slug} className="event-skeleton__home-section">
          <SkeletonSectionContent kind="grid" title={category.name} />
        </section>
      ))}
      <section className="event-skeleton__home-section">
        <SkeletonSectionContent kind="grid" title="Chưa phân loại" />
      </section>
    </div>
  );
}

/** Keeps independently fetched home sections in place after the main feed arrives. */
export function HomeSectionSkeleton({
  kind,
  title,
}: {
  kind: HomeSectionSkeletonKind;
  title: string;
}) {
  const spacing = kind === 'hero' ? 'pt-5 sm:pt-6' : 'pt-10 sm:pt-12';
  return (
    <section className={`event-skeleton__home-section mx-auto w-full max-w-page px-4 ${spacing}`}>
      <SkeletonFrame>
        {kind === 'hero' ? <SkeletonHero /> : <SkeletonSectionContent kind={kind} title={title} />}
      </SkeletonFrame>
    </section>
  );
}
