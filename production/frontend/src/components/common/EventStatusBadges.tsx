import type { EventBadge } from '../../catalog/eventPresentation';

const colors = {
  live: 'bg-red-600 text-white', ended: 'bg-orange-600 text-white',
  neutral: 'bg-slate-900/95 text-white', free: 'bg-emerald-700 text-white',
};

/** The same corner labels on every discovery card, including hero and posters. */
export function EventStatusBadges({ badges = [] }: { badges?: EventBadge[] }) {
  if (!badges.length) return null;
  return <div className="absolute right-2 top-2 z-10 flex max-w-[calc(100%-1rem)] flex-col items-end gap-1">
    {badges.map((badge) => <span key={badge.label} className={`inline-flex items-center gap-1.5 rounded-lg px-2.5 py-1 text-xs font-bold ${colors[badge.tone]}`}>
      {badge.tone === 'live' && <span aria-hidden="true" className="h-1.5 w-1.5 shrink-0 rounded-full bg-white motion-safe:animate-pulse" />}
      {badge.label}
    </span>)}
  </div>;
}
