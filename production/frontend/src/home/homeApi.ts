import { catalogApi } from '../shared/catalogApi';
import type { PagedResult } from '../shared/catalogApi';
import { toDisplayEvent } from '../catalog/catalogUtils';

interface FetchHomeApiEventsOptions {
  q?: string;
  page?: number;
  pageSize?: number;
  signal?: AbortSignal;
}

export async function fetchHomeApiEvents(
  options: FetchHomeApiEventsOptions = {},
): Promise<PagedResult<ReturnType<typeof toDisplayEvent>>> {
  const { q, page = 1, pageSize = 20, signal } = options;
  const result = await catalogApi.getPublicEventsPaged(q, undefined, undefined, undefined, page, pageSize, signal);
  return {
    ...result,
    items: result.items.map((event) => ({
      ...toDisplayEvent(event),
      category: event.category?.trim() || 'Chưa phân loại',
    })),
  };
}

/** Public paginated search endpoint with server-side filtering and paging */
export async function fetchCatalogApiEventsPaged(
  q?: string, category?: string, from?: string, to?: string, page?: number, pageSize?: number, signal?: AbortSignal
) {
  return catalogApi.getPublicEventsPaged(q, category, from, to, page, pageSize, signal);
}
