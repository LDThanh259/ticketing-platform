import { apiFetch } from './apiClient.v2';
import type { EventStatusNumber } from './catalogApi';

export type ImportEvent = {
  eventId: string;
  sourceId: string;
  datasetId: string;
  title: string;
  organizerName: string | null;
  sourceStatus: 'partial' | 'complete' | 'unverified';
  eventStatus: EventStatusNumber;
  shows: number;
  ticketTypes: number;
  importedAt: string;
  updatedAt: string;
};

export type InventoryRow = {
  sourceId: string | null;
  eventId: string;
  showId: string | null;
  showStartAt: string | null;
  ticketTypeId: string | null;
  ticketName: string | null;
  layout: 'Seated' | 'Ga' | null;
  capacity: number | null;
  bucketCapacity: number | null;
  unitCount: number;
  issues: string[];
};

export type ImportDashboard = {
  batches: { datasetId: string; lastImportedAt: string; count: number }[];
  totals: { total: number; partial: number; unverified: number; published: number };
  items: ImportEvent[];
  inventory: InventoryRow[] | null;
  checkedAt: string;
  page: number;
  pageSize: number;
};

export function getImportDashboard(query: URLSearchParams, signal: AbortSignal) {
  return apiFetch<ImportDashboard>('/api/catalog/imports/dashboard?' + query.toString(), {
    signal,
  });
}
