import { apiFetch } from './apiClient.v2';

export interface AvailabilitySeat {
  id: string;
  ticketTypeId: string;
  seatDefinitionId: string;
  status: number;
  version: number;
  rowLabel: string;
  seatNumber: string;
}

export interface AvailabilityBucket {
  id: string;
  ticketTypeId: string;
  version: number;
  available: number;
}

export interface AvailabilitySnapshot {
  showId: string;
  snapshotVersion: number;
  serverTime: string;
  seats: AvailabilitySeat[];
  buckets: AvailabilityBucket[];
}

export const inventoryApi = {
  getAvailability(showId: string, signal?: AbortSignal) {
    return apiFetch<AvailabilitySnapshot>(`/api/inventory/shows/${encodeURIComponent(showId)}/availability`, { signal });
  },
};
