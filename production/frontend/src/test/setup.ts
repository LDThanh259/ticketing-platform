import { afterEach, beforeEach } from 'vitest';
import { cleanup } from '@testing-library/react';
import '@testing-library/jest-dom/vitest';

// Motion/Presence của Arc chờ animation kết thúc qua rAF + kiểm tra style.
// jsdom mặc định không có rAF (hoặc chạy chậm) khiến test treo tới hết timeout.
// Cho rAF chạy qua setTimeout 0 (không đồng bộ — cách đồng bộ gây đệ quy):
// đủ nhanh cho exit animations ngắn của Arc mà không phá vòng lặp frame của Motion.

// jsdom does not implement the native dialog methods.
HTMLDialogElement.prototype.showModal = function () { this.open = true; };
HTMLDialogElement.prototype.close = function () { this.open = false; };

// jsdom lacks pointer capture / scroll APIs that Radix Select/Dialog call on open.
if (typeof HTMLElement !== 'undefined') {
  HTMLElement.prototype.hasPointerCapture ??= () => false;
  HTMLElement.prototype.setPointerCapture ??= () => {};
  HTMLElement.prototype.releasePointerCapture ??= () => {};
  HTMLElement.prototype.scrollIntoView ??= () => {};
}
// Radix Popper đã tự guard khi thiếu ResizeObserver trong jsdom (useSize bỏ qua quan sát),
// nên không polyfill RO ở đây — bản tự chế khiến vòng lặp đo kích thước không bao giờ dừng.

Object.defineProperty(window, 'matchMedia', {
  writable: true,
  value: (query: string) => ({
    matches: false,
    media: query,
    onchange: null,
    addListener: () => {},
    removeListener: () => {},
    addEventListener: () => {},
    removeEventListener: () => {},
    dispatchEvent: () => false,
  }),
});

if (typeof window !== 'undefined' && typeof window.requestAnimationFrame === 'undefined') {
  window.requestAnimationFrame = (callback: FrameRequestCallback) =>
    window.setTimeout(() => callback(performance.now()), 0) as unknown as number;
  window.cancelAnimationFrame = (id: number) => window.clearTimeout(id);
}

afterEach(() => {
  cleanup();
  localStorage.clear();
  sessionStorage.clear();
});

beforeEach(() => {
  // Existing component fixtures represent one selected organization.
  localStorage.setItem('ticketing.currentOrganizationId', 'test-organization');
});
