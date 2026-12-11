/** Reserve the same image and text space as loaded event cards. */
export function EventGridSkeleton({ hero = false }: { hero?: boolean }) {
  return <div role="status" aria-label="Đang tải sự kiện...">
    <span className="sr-only">Đang tải sự kiện...</span>
    {hero ? <div aria-hidden="true" className="grid gap-4 lg:grid-cols-2">
      {[0, 1].map((index) => <div key={index} className={`${index ? 'hidden lg:block' : ''} aspect-[16/10] rounded-2xl bg-base-card motion-safe:animate-pulse sm:aspect-video`} />)}
    </div> : <div aria-hidden="true" className="grid grid-cols-1 gap-x-3 gap-y-7 sm:grid-cols-2 lg:grid-cols-3 xl:grid-cols-4">
      {Array.from({ length: 8 }, (_, index) => <div key={index} className="space-y-3 motion-safe:animate-pulse">
        <div className="aspect-video rounded-xl bg-base-card" />
        <div className="h-10 rounded bg-base-card" />
        <div className="h-4 w-1/2 rounded bg-base-card" />
        <div className="h-5 w-3/4 rounded bg-base-card" />
      </div>)}
    </div>}
  </div>;
}
