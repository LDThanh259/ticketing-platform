export interface ProblemDetails {
  title?: string;
  status?: number;
  detail?: string;
  correlationId?: string;
}

export * from './apiClient.v2';

// Ghi chú: `useApiClient().createReservedHold` từng POST tới `/api/holds/reserved` với
// body `{ showId, inventoryUnitIds }` — KHÔNG route nào tồn tại ở backend và body sai
// contract. Đã gỡ cùng `HoldRequest`/`HoldResponse`. Hành trình mua vé dùng `bookingApi`
// trong ./bookingApi.ts (đã đối chiếu BookingPublicEndpoints/BookingContracts).
