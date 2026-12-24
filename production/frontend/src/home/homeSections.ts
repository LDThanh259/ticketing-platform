import { EVENT_CATEGORIES } from '../shared/eventCategories';

export const HOME_PREVIEW_SIZE = 8;
export const HOME_TRENDING_SIZE = 4;

export type HomeSectionQuery = {
  categorySlugs?: string[];
  uncategorized?: boolean;
  featured?: boolean;
  sort?: 'trending';
  from?: string;
  to?: string;
};

export type HomeSectionDefinition = {
  key: string;
  title: string;
  kind: 'special' | 'trending' | 'date-range' | 'category' | 'uncategorized';
  query: HomeSectionQuery;
  showMore: boolean;
};

function dateOnly(value: Date): string {
  return [
    value.getFullYear(),
    String(value.getMonth() + 1).padStart(2, '0'),
    String(value.getDate()).padStart(2, '0'),
  ].join('-');
}

export function getCurrentWeekend(now = new Date()): { from: string; to: string } {
  const saturday = new Date(now);
  saturday.setDate(now.getDate() + (6 - now.getDay()));
  saturday.setHours(0, 0, 0, 0);
  const sunday = new Date(saturday);
  sunday.setDate(saturday.getDate() + 1);
  return { from: dateOnly(saturday), to: dateOnly(sunday) };
}

export function getHomeSections(now = new Date()): HomeSectionDefinition[] {
  const weekend = getCurrentWeekend(now);
  return [
    { key: 'special', title: 'Sự kiện đặc biệt', kind: 'special', query: { featured: true }, showMore: true },
    { key: 'trending', title: 'Sự kiện xu hướng', kind: 'trending', query: { sort: 'trending' }, showMore: true },
    { key: 'weekend', title: 'Sự kiện cuối tuần', kind: 'date-range', query: weekend, showMore: true },
    { key: 'uncategorized', title: 'Chưa phân loại', kind: 'uncategorized', query: { uncategorized: true }, showMore: true },
    ...EVENT_CATEGORIES.map((category) => ({
      key: category.slug,
      title: category.name,
      kind: 'category' as const,
      query: { categorySlugs: [category.slug] },
      showMore: true,
    })),
  ];
}
