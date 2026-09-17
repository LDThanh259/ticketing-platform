import { catalogApi } from '../shared/catalogApi';
import { toDisplayEvent } from '../catalog/catalogUtils';

/** Public Published/Completed events, with categories exactly as supplied by the API. */
export async function fetchHomeApiEvents(signal?: AbortSignal) {
  const events = await catalogApi.getPublicEvents(signal);
  return events.map((event) => ({
    ...toDisplayEvent(event),
    category: event.category?.trim() || 'Chưa phân loại',
  }));
}
