export interface EventCategory {
  slug: string;
  name: string;
}

export const EVENT_CATEGORIES: readonly EventCategory[] = [
  { slug: 'live-music', name: 'Nhạc sống' },
  { slug: 'stage-art', name: 'Sân khấu & Nghệ thuật' },
  { slug: 'sport', name: 'Thể thao' },
  { slug: 'festival-market', name: 'Lễ hội & Hội chợ' },
  { slug: 'exhibition', name: 'Triển lãm' },
  { slug: 'food', name: 'Ẩm thực' },
  { slug: 'family-kids', name: 'Gia đình & Thiếu nhi' },
  { slug: 'workshop', name: 'Hội thảo & Workshop' },
  { slug: 'travel-experience', name: 'Tham quan & Trải nghiệm' },
];

export function getCategoryBySlug(slug: string): EventCategory | undefined {
  const normalized = slug.trim().toLowerCase();
  return EVENT_CATEGORIES.find((category) => category.slug === normalized);
}

export function getCategoryName(slug: string): string {
  return getCategoryBySlug(slug)?.name ?? 'Chưa phân loại';
}
