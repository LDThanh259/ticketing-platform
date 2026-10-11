import { catalogApi } from '../shared/catalogApi';
import type { PagedResult } from '../shared/catalogApi';
import { toDisplayEvent } from '../catalog/catalogUtils';

interface FetchHomeApiEventsOptions {
  q?: string;
  categorySlugs?: string[];
  page?: number;
  pageSize?: number;
  featured?: boolean;
  uncategorized?: boolean;
  sort?: 'trending';
  from?: string;
  to?: string;
  signal?: AbortSignal;
}

export async function fetchHomeApiEvents(
  options: FetchHomeApiEventsOptions = {},
): Promise<PagedResult<ReturnType<typeof toDisplayEvent>>> {
  const { q, categorySlugs, page = 1, pageSize = 20, featured, uncategorized, sort, from, to, signal } = options;
  const result = await catalogApi.getPublicEventsPaged({
    q,
    categorySlug: categorySlugs?.length === 1 ? categorySlugs[0] : undefined,
    categorySlugs: categorySlugs && categorySlugs.length > 1 ? categorySlugs : undefined,
    uncategorized,
    featured,
    sort,
    from,
    to,
    page,
    pageSize,
    signal,
  });
  return {
    ...result,
    items: result.items.map((event) => {
      const mapped = toDisplayEvent(event);
      return mapped.category === 'Sự kiện' && !event.categories?.length && !event.categorySlug && !event.categorySlugs?.length
        ? { ...mapped, category: 'Chưa phân loại' }
        : mapped;
    }),
  };
}

/** Public paginated search endpoint with server-side filtering and paging */
export async function fetchCatalogApiEventsPaged(
  q?: string, categorySlug?: string, from?: string, to?: string, page?: number, pageSize?: number, signal?: AbortSignal
) {
  return catalogApi.getPublicEventsPaged({ q, categorySlug, from, to, page, pageSize, signal });
}
