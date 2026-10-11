// Tách riêng để test kiểm tra "đã redirect tới URL provider" mà không cần điều hướng
// thật trong jsdom (jsdom không implement navigation).
export function redirectToProvider(url: string): void {
  window.location.assign(url);
}
