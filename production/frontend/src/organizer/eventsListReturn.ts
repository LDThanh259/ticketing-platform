/**
 * Bộ lọc của danh sách sự kiện, giữ trong URL (?tab=&q=&page=) và nhớ lại trong phiên để
 * "← Tất cả sự kiện" trong một sự kiện đưa về đúng danh sách đang lọc (quy tắc hành vi 3).
 */
const STORAGE_KEY = 'oc.eventsListSearch';

export function rememberEventsListSearch(search: string) {
  try { window.sessionStorage.setItem(STORAGE_KEY, search); } catch { /* chế độ riêng tư: bỏ qua */ }
}

export function eventsListPath(): string {
  try {
    const search = window.sessionStorage.getItem(STORAGE_KEY) ?? '';
    return search && search.startsWith('?') ? `/my-events${search}` : '/my-events';
  } catch {
    return '/my-events';
  }
}
