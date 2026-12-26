import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import {
  AlertTriangle,
  ArrowLeft,
  ArrowRight,
  Calendar,
  Check,
  CloudCheck,
  CloudUpload,
  Copy,
  Ellipsis,
  Layers,
  Minus,
  Redo2,
  Undo2,
  Users,
  ChevronDown,
  ChevronLeft,
  ChevronRight,
  ChevronUp,
  Download,
  Eye,
  Hand,
  ImagePlus,
  Loader2,
  Lock,
  MapPin,
  MousePointer2,
  PenTool,
  Plus,
  RotateCw,
  Save,
  SquarePlus,
  Trash2,
  Unlink,
  Upload,
  ZoomIn,
  ZoomOut,
  Maximize,
  X,
} from 'lucide-react';
import { useNavigate, useParams, useSearchParams } from 'react-router-dom';
import {
  Image as KonvaImage,
  Layer,
  Line,
  Circle,
  Rect,
  Stage,
  Text as KonvaText,
} from 'react-konva';
import type Konva from 'konva';
import { useToast } from '../components/ui/Toast';
import { useConfirm } from '../components/ui/ConfirmDialog';
import {
  catalogApi,
  uploadMediaFile,
  TicketSalesMode,
  isMappedMode,
  isGaMode,
  isUnconfiguredMode,
} from '../shared/catalogApi';
import {
  mapApi,
  resolveMapImageUrl,
  type MapSectionDto,
  type SaveVenueMapRequest,
  type SaveVenueMapResult,
  type VenueMapDto,
} from '../shared/mapApi';
import { ApiError } from '../shared/apiTypes';
import { eventStatusNumber } from '../admin/catalogLabels';

interface ServerShowDraft {
  showConfigRevision?: number;
  draftGeneration?: number;
  zones?: EditorZone[];
  bgImageUrl?: string;
  bgRotation?: number;
  ticketAssignments?: Array<{
    ticketTypeId: string;
    salesMode?: TicketSalesMode;
    sectionId?: string | null;
    overrideCapacity?: number | null;
  }>;
}

/** Lý do khoá map khi event không còn ở trạng thái cho phép sửa sơ đồ. */
const MAP_READONLY_REASON = 'Sự kiện đã phát hành; sơ đồ chỗ ngồi ở trạng thái chỉ xem.';

interface ServerEventDraft {
  selectedShowId?: string | null;
  shows?: Record<string, ServerShowDraft>;
}
import { mediaIdFromDownloadUrl, useScopedMediaResource } from '../shared/ScopedMediaImage';
import { MapReview, TicketAssignments, ZoneSetup, ZoneList, CanvasToolbar } from './ShowMapPanels';
import {
  zoneDraft,
  showDate,
  showTime,
  ticketCount,
  ticketForZone,
  committedShow,
  summarizeMap,
  ticketMapped,
} from './showMapLayout';
import {
  editorSeatLayout,
  editorZoneBounds,
  editorZoneTitle,
  zoneRectangle,
} from './editorCanvasLayout';
import { CopyShowMapDialog } from './CopyShowMapDialog';
import { hasShowMap } from './showMapCopy';
import './showMap.css';
import {
  mapIdKey,
  validateEditorZones,
  validationMessage,
  validatePolygon,
  type MapValidationIssue,
} from './mapValidation';
import {
  editorZoneSignature,
  mapContentMatches,
  mergeZoneThreeWay,
  venueSnapshotsMatch,
} from './mapRecovery';
import { MAP_LIMITS, MapImportError, parseMapImport } from './mapImportExport';
import OrganizerLayout from '../organizer/OrganizerLayout';
import {
  MapEditorSteps,
  ShowSelectorBar,
  ShowTicketsPanel,
  ShowPreviewView,
  CreateShowModal,
  EditShowModal,
  CreateTicketModal,
  EditTicketModal,
  ShowSwitchConfirmModal,
} from './MapEditorUnifiedComponents';
import type {
  EventEditorDto,
  ShowEditorDto,
  ShowPreviewDto,
  TicketAssignmentRequest,
  TicketTypeDto,
} from '../shared/catalogApi';

import { getCurrentOrganizationId } from '../shared/organizationContext';
import { LoadingState } from '../components/ui/LoadingState';
import VenueSeatingMapView from './VenueSeatingMapView';
import {
  PRESET_COLORS,
  buildExportPayload,
  computeSeatRadius,
  defaultRowLabel,
  displaySeatRows,
  editorZoneToRequest,
  editorZonesToVenueMap,
  editorZonesToSnapshot,
  materializeSeatLayout,
  nextClientId,
  nextSeatNumber,
  polygonBBox,
  rotatedSize,
  rotatePointsOnce,
  rotateSeatsOnce,
  sectionToEditorZone,
  zoneSeatCapacity,
  type EditorZone,
} from './mapModel';

// ============================================================
// Constants
// ============================================================

const ZOOM_MIN = 0.15;
const ZOOM_MAX = 6;
const CANVAS_FALLBACK_WIDTH = 1200;
const CANVAS_FALLBACK_HEIGHT = 800;

type Tool = 'select' | 'draw' | 'pan' | 'addSeat';

// A show may have a saved layout without a legacy mapVersionId (layout-only copy).
// Never swap in the venue template on a failed read of an existing show map.
async function loadShowMap(show: ShowEditorDto) {
  if (show.showMap) return show.showMap;
  if (show.showMapRevision) {
    const preview = await catalogApi.getShowPreview(show.showId);
    if (preview.showId !== show.showId || preview.configRevision !== show.configRevision)
      throw new Error('Sơ đồ của suất này đã thay đổi. Hãy mở lại sự kiện.');
    return preview.map;
  }
  return show.mapVersionId ? mapApi.getMapVersion(show.mapVersionId) : null;
}

/** Hạng vé của sự kiện (từ getMyEvent) — dùng để liên kết khu vực ↔ hạng vé ngay trong editor. */
interface EventTicketLink {
  id: string;
  showId: string;
  mapVersionId?: string;
  name: string;
  capacity: number;
  seatMapSectionId?: string;
  seatDefinitionIds?: string[];
  revision?: number;
}

interface PendingRelink {
  sectionId?: string;
  sectionClientId?: string;
  sectionName?: string;
  /** Original server section; retained so a relink can trigger the safe move phase. */
  fromSectionId?: string;
  seatDefinitionIds?: string[];
  seatDefinitionIdsSpecified?: boolean;
  capacity?: number;
}

type VersionSyncStage = 'first-put' | 'first' | 'second-put' | 'second-sync';

const PENDING_RELINKS_STORAGE_PREFIX = 'ticketing.map-editor.pending-relinks:v2';
const MAP_DRAFT_STORAGE_PREFIX = 'ticketing.map-editor.draft:v2';
const PENDING_RELINKS_SCHEMA_VERSION = 2 as const;
const MAP_DRAFT_SCHEMA_VERSION = 2 as const;
const MAP_DRAFT_MAX_AGE_MS = 24 * 60 * 60 * 1000;
export const MAP_DRAFT_MAX_BYTES = 1024 * 1024;
export const MAP_DRAFT_MAX_TOTAL_BYTES = 4 * 1024 * 1024;
const MAP_DRAFT_MAX_KEYS = 20;
const MAP_DRAFT_MAX_RELINKS = 500;
const MAP_DRAFT_MAX_EXPECTED_VERSION_LENGTH = 512;
const MAP_DRAFT_FUTURE_SKEW_MS = 5 * 60 * 1000;

function isMapEditorStorageKey(key: string): boolean {
  return (
    key.startsWith('ticketing.map-editor.draft:') ||
    key.startsWith('ticketing.map-editor.pending-relinks:')
  );
}

function storageBytes(value: string): number {
  return new TextEncoder().encode(value).byteLength;
}

function isFreshSavedAt(value: unknown, now: number): value is number {
  return (
    typeof value === 'number' &&
    Number.isFinite(value) &&
    value >= 0 &&
    value <= now + MAP_DRAFT_FUTURE_SKEW_MS &&
    now - value <= MAP_DRAFT_MAX_AGE_MS
  );
}

function isStoredExpectedVersion(value: unknown): value is string | number | undefined {
  if (value === undefined) return true;
  // Only the canonical MapDefinition token: non-negative int64 as a number or a
  // digit string. A corrupt draft with "abc"/-1/1.5 could only earn a 400 from
  // the If-Match check, so it is dropped at the storage boundary instead.
  if (typeof value === 'number') return Number.isSafeInteger(value) && value >= 0;
  return (
    typeof value === 'string' &&
    value.length > 0 &&
    value.length <= MAP_DRAFT_MAX_EXPECTED_VERSION_LENGTH &&
    /^\d+$/.test(value)
  );
}

function pruneMapEditorStorage(now: number, protectedKeys: readonly string[] = []): void {
  if (typeof window === 'undefined') return;
  try {
    const entries: Array<{ key: string; bytes: number; savedAt: number }> = [];
    for (let index = window.sessionStorage.length - 1; index >= 0; index -= 1) {
      const key = window.sessionStorage.key(index);
      if (!key || !isMapEditorStorageKey(key)) continue;
      const raw = window.sessionStorage.getItem(key);
      if (raw == null) continue;
      let savedAt: unknown;
      try {
        const parsed: unknown = JSON.parse(raw);
        const envelope =
          parsed && typeof parsed === 'object' && !Array.isArray(parsed)
            ? (parsed as { scope?: unknown; schemaVersion?: unknown; savedAt?: unknown })
            : undefined;
        savedAt = envelope?.savedAt;
        if (
          !envelope ||
          typeof envelope.scope !== 'string' ||
          envelope.schemaVersion !== MAP_DRAFT_SCHEMA_VERSION
        ) {
          window.sessionStorage.removeItem(key);
          continue;
        }
      } catch {
        window.sessionStorage.removeItem(key);
        continue;
      }
      if (!isFreshSavedAt(savedAt, now)) {
        window.sessionStorage.removeItem(key);
        continue;
      }
      const bytes = storageBytes(raw);
      if (bytes > MAP_DRAFT_MAX_BYTES) {
        window.sessionStorage.removeItem(key);
        continue;
      }
      entries.push({ key, bytes, savedAt });
    }

    entries.sort((left, right) => left.savedAt - right.savedAt);
    let totalBytes = entries.reduce((total, entry) => total + entry.bytes, 0);
    while (entries.length > MAP_DRAFT_MAX_KEYS || totalBytes > MAP_DRAFT_MAX_TOTAL_BYTES) {
      const oldestIndex = entries.findIndex((entry) => !protectedKeys.includes(entry.key));
      if (oldestIndex < 0) break;
      const [oldest] = entries.splice(oldestIndex, 1);
      window.sessionStorage.removeItem(oldest.key);
      totalBytes -= oldest.bytes;
    }
  } catch {
    // Storage is best-effort; an unavailable backend must not break the editor.
  }
}

// Keep raw tenant identifiers out of storage keys; the server still authorizes every load/save.
export function mapDraftStorageScope(
  organizerId: string | undefined,
  organizationId = getCurrentOrganizationId()
): string | undefined {
  const tenant = organizerId?.trim();
  if (!tenant) return undefined;
  const source = JSON.stringify([organizationId?.trim() || null, tenant]);
  let hash = 2166136261;
  for (let index = 0; index < source.length; index += 1) {
    hash ^= source.charCodeAt(index);
    hash = Math.imul(hash, 16777619);
  }
  return (hash >>> 0).toString(36);
}

export function pendingRelinkStorageKey(
  eventId?: string,
  scope?: string,
  venueId?: string | null
): string | undefined {
  if (!scope) return undefined;
  if (eventId) return `${PENDING_RELINKS_STORAGE_PREFIX}:${scope}:${encodeURIComponent(eventId)}`;
  if (venueId)
    return `${PENDING_RELINKS_STORAGE_PREFIX}:${scope}:venue:${encodeURIComponent(venueId)}`;
  return undefined;
}

function readPendingRelinks(
  eventId: string | undefined,
  scope: string | undefined,
  ticketIds: ReadonlySet<string>
): Map<string, PendingRelink> {
  const key = pendingRelinkStorageKey(eventId, scope);
  if (!key || typeof window === 'undefined') return new Map();
  const now = Date.now();
  pruneMapEditorStorage(now, [key, mapDraftStorageKey(eventId, scope)!]);
  try {
    const raw = window.sessionStorage.getItem(key);
    if (raw == null || storageBytes(raw) > MAP_DRAFT_MAX_BYTES) {
      window.sessionStorage.removeItem(key);
      return new Map();
    }
    const parsed: unknown = JSON.parse(raw);
    if (!parsed || typeof parsed !== 'object' || Array.isArray(parsed)) {
      window.sessionStorage.removeItem(key);
      return new Map();
    }
    const envelope = parsed as {
      scope?: unknown;
      schemaVersion?: unknown;
      savedAt?: unknown;
      entries?: unknown;
    };
    if (
      envelope.scope !== scope ||
      envelope.schemaVersion !== PENDING_RELINKS_SCHEMA_VERSION ||
      !isFreshSavedAt(envelope.savedAt, now) ||
      !Array.isArray(envelope.entries) ||
      envelope.entries.length > MAP_DRAFT_MAX_RELINKS
    ) {
      window.sessionStorage.removeItem(key);
      return new Map();
    }
    const result = new Map<string, PendingRelink>();
    let malformed = false;
    for (const item of envelope.entries) {
      if (!item || typeof item !== 'object' || Array.isArray(item)) {
        malformed = true;
        continue;
      }
      const entry = item as {
        ticketId?: unknown;
        sectionId?: unknown;
        sectionClientId?: unknown;
        sectionName?: unknown;
        fromSectionId?: unknown;
        seatDefinitionIds?: unknown;
        seatDefinitionIdsSpecified?: unknown;
        capacity?: unknown;
      };
      if (typeof entry.ticketId !== 'string') {
        malformed = true;
        continue;
      }
      if (!ticketIds.has(entry.ticketId)) continue;
      if (entry.sectionId !== undefined && typeof entry.sectionId !== 'string') {
        malformed = true;
        continue;
      }
      if (entry.sectionClientId !== undefined && typeof entry.sectionClientId !== 'string') {
        malformed = true;
        continue;
      }
      if (entry.sectionName !== undefined && typeof entry.sectionName !== 'string') {
        malformed = true;
        continue;
      }
      if (entry.fromSectionId !== undefined && typeof entry.fromSectionId !== 'string') {
        malformed = true;
        continue;
      }
      if (
        entry.seatDefinitionIds !== undefined &&
        (!Array.isArray(entry.seatDefinitionIds) ||
          entry.seatDefinitionIds.some((seatId) => typeof seatId !== 'string'))
      ) {
        malformed = true;
        continue;
      }
      if (
        entry.seatDefinitionIdsSpecified !== undefined &&
        typeof entry.seatDefinitionIdsSpecified !== 'boolean'
      ) {
        malformed = true;
        continue;
      }
      if (
        entry.capacity !== undefined &&
        (typeof entry.capacity !== 'number' || !Number.isFinite(entry.capacity))
      ) {
        malformed = true;
        continue;
      }
      result.set(entry.ticketId, {
        sectionId: entry.sectionId,
        sectionClientId: entry.sectionClientId,
        sectionName: entry.sectionName,
        fromSectionId: entry.fromSectionId,
        seatDefinitionIds: entry.seatDefinitionIds,
        seatDefinitionIdsSpecified: entry.seatDefinitionIdsSpecified,
        capacity: entry.capacity,
      });
    }
    if (malformed) {
      window.sessionStorage.removeItem(key);
      return new Map();
    }
    return result;
  } catch {
    window.sessionStorage.removeItem(key);
    return new Map();
  }
}

function persistPendingRelinks(
  eventId: string | undefined,
  scope: string | undefined,
  pending: ReadonlyMap<string, PendingRelink>,
  venueId?: string | null
): void {
  const key = pendingRelinkStorageKey(eventId, scope, venueId);
  if (!key || typeof window === 'undefined') return;
  const now = Date.now();
  pruneMapEditorStorage(now, [key, mapDraftStorageKey(eventId, scope, venueId)!]);
  try {
    if (pending.size === 0) {
      window.sessionStorage.removeItem(key);
      return;
    }
    if (pending.size > MAP_DRAFT_MAX_RELINKS) {
      window.sessionStorage.removeItem(key);
      return;
    }
    const serialized = JSON.stringify({
      scope,
      schemaVersion: PENDING_RELINKS_SCHEMA_VERSION,
      savedAt: now,
      entries: [...pending.entries()].map(([ticketId, target]) => ({ ticketId, ...target })),
    });
    if (storageBytes(serialized) > MAP_DRAFT_MAX_BYTES) {
      window.sessionStorage.removeItem(key);
      return;
    }
    window.sessionStorage.setItem(key, serialized);
    pruneMapEditorStorage(now, [key, mapDraftStorageKey(eventId, scope, venueId)!]);
  } catch {
    window.sessionStorage.removeItem(key);
    // Storage is best-effort; the in-memory queue remains authoritative for this tab.
  }
}

export interface PersistedMapDraft {
  venueId: string;
  zones: EditorZone[];
  baselineZones?: EditorZone[];
  baselineMapImageUrl?: string;
  baselineMapImageRotation?: number;
  mapImageUrl?: string;
  mapImageRotation: number;
  expectedVersion?: string | number;
  mapVersionId?: string;
  eventShows?: Array<{ id: string; mapVersionId?: string }>;
  versionResourceId?: string;
  versionSyncStage?: VersionSyncStage;
  mapDirty: boolean;
  pendingRelinks: Array<[string, PendingRelink]>;
  retiredZones?: EditorZone[];
}

// UUID casing can change on JSON import. Retire and restore by identity while
// leaving the IDs on the zones intact for serialization.
function updateRetiredZones(
  retired: Map<string, EditorZone>,
  candidates: EditorZone[],
  active: EditorZone[]
) {
  for (const zone of candidates) {
    if (zone.id) retired.set(mapIdKey(zone.id), zone);
  }
  for (const zone of active) {
    if (zone.id) retired.delete(mapIdKey(zone.id));
  }
}

interface MapDraftEnvelope extends PersistedMapDraft {
  eventId?: string;
  venueId: string;
  scope: string;
  schemaVersion: 2;
  savedAt: number;
}

export function mapDraftStorageKey(
  eventId?: string,
  scope?: string,
  venueId?: string | null
): string | undefined {
  if (!scope) return undefined;
  if (eventId) return `${MAP_DRAFT_STORAGE_PREFIX}:${scope}:${encodeURIComponent(eventId)}`;
  if (venueId) return `${MAP_DRAFT_STORAGE_PREFIX}:${scope}:venue:${encodeURIComponent(venueId)}`;
  return undefined;
}

function isStoredRow(value: unknown): boolean {
  if (!value || typeof value !== 'object' || Array.isArray(value)) return false;
  const row = value as Record<string, unknown>;
  const seatCount = row.seatCount;
  if (
    typeof row.label !== 'string' ||
    typeof seatCount !== 'number' ||
    !Number.isInteger(seatCount) ||
    seatCount < 0 ||
    seatCount > MAP_LIMITS.seatsPerRow
  )
    return false;
  if (row.id != null && typeof row.id !== 'string') return false;
  if (
    row.seatIds != null &&
    (!Array.isArray(row.seatIds) ||
      row.seatIds.length > MAP_LIMITS.seatsPerRow ||
      row.seatIds.some((id) => typeof id !== 'string' || !id.trim()))
  )
    return false;
  if (
    row.seats != null &&
    (!Array.isArray(row.seats) ||
      row.seats.length > MAP_LIMITS.seatsPerRow ||
      row.seats.some((seat) => {
        if (!seat || typeof seat !== 'object' || Array.isArray(seat)) return true;
        const item = seat as Record<string, unknown>;
        return (
          typeof item.n !== 'string' ||
          typeof item.active !== 'boolean' ||
          typeof item.x !== 'number' ||
          !Number.isFinite(item.x) ||
          typeof item.y !== 'number' ||
          !Number.isFinite(item.y) ||
          (item.id != null && typeof item.id !== 'string') ||
          (item.positioned != null && typeof item.positioned !== 'boolean')
        );
      }))
  )
    return false;
  return true;
}

function isStoredZone(value: unknown): value is EditorZone {
  if (!value || typeof value !== 'object' || Array.isArray(value)) return false;
  const zone = value as Record<string, unknown>;
  return (
    (zone.id == null || typeof zone.id === 'string') &&
    typeof zone.clientId === 'string' &&
    typeof zone.name === 'string' &&
    (zone.type === 0 || zone.type === 1) &&
    Array.isArray(zone.points) &&
    zone.points.length <= (MAP_LIMITS.polygonVertices + 1) * 2 &&
    zone.points.length % 2 === 0 &&
    zone.points.every(
      (point) =>
        typeof point === 'number' &&
        Number.isFinite(point) &&
        Math.abs(point) <= MAP_LIMITS.coordinate
    ) &&
    typeof zone.color === 'string' &&
    typeof zone.gaCapacity === 'number' &&
    Number.isFinite(zone.gaCapacity) &&
    zone.gaCapacity >= 0 &&
    zone.gaCapacity <= MAP_LIMITS.gaCapacity &&
    Array.isArray(zone.rows) &&
    zone.rows.length <= MAP_LIMITS.rowsPerSection &&
    zone.rows.every(isStoredRow)
  );
}

function isStoredRelink(value: unknown): boolean {
  if (
    !Array.isArray(value) ||
    value.length !== 2 ||
    typeof value[0] !== 'string' ||
    !value[1] ||
    typeof value[1] !== 'object'
  )
    return false;
  const target = value[1] as Record<string, unknown>;
  return (
    (target.sectionId == null || typeof target.sectionId === 'string') &&
    (target.sectionClientId == null || typeof target.sectionClientId === 'string') &&
    (target.sectionName == null || typeof target.sectionName === 'string') &&
    (target.fromSectionId == null || typeof target.fromSectionId === 'string') &&
    (target.seatDefinitionIds == null ||
      (Array.isArray(target.seatDefinitionIds) &&
        target.seatDefinitionIds.every((id) => typeof id === 'string'))) &&
    (target.seatDefinitionIdsSpecified == null ||
      typeof target.seatDefinitionIdsSpecified === 'boolean') &&
    (target.capacity == null ||
      (typeof target.capacity === 'number' && Number.isFinite(target.capacity)))
  );
}

function sameRevision(
  a: string | number | null | undefined,
  b: string | number | null | undefined
): boolean {
  return a != null && b != null && String(a) === String(b);
}

function isBoundedStoredDraft(draft: Record<string, unknown>): boolean {
  if (
    !Array.isArray(draft.zones) ||
    draft.zones.length > MAP_LIMITS.sections ||
    !draft.zones.every(isStoredZone) ||
    !Array.isArray(draft.pendingRelinks) ||
    draft.pendingRelinks.length > MAP_DRAFT_MAX_RELINKS ||
    !draft.pendingRelinks.every(isStoredRelink)
  )
    return false;
  if (
    draft.eventShows != null &&
    (!Array.isArray(draft.eventShows) || draft.eventShows.length > MAP_LIMITS.sections)
  )
    return false;
  if (
    draft.baselineZones != null &&
    (!Array.isArray(draft.baselineZones) ||
      draft.baselineZones.length > MAP_LIMITS.sections ||
      !draft.baselineZones.every(isStoredZone))
  )
    return false;
  if (draft.baselineMapImageUrl != null && typeof draft.baselineMapImageUrl !== 'string')
    return false;
  if (
    draft.baselineMapImageRotation != null &&
    draft.baselineMapImageRotation !== 0 &&
    draft.baselineMapImageRotation !== 90 &&
    draft.baselineMapImageRotation !== 180 &&
    draft.baselineMapImageRotation !== 270
  )
    return false;
  if (
    draft.retiredZones != null &&
    (!Array.isArray(draft.retiredZones) ||
      draft.retiredZones.length > MAP_LIMITS.sections ||
      !draft.retiredZones.every(isStoredZone))
  )
    return false;
  let rowCount = 0;
  let seatCount = 0;
  for (const zone of draft.zones as EditorZone[]) {
    rowCount += zone.rows.length;
    seatCount += zone.rows.reduce((total, row) => total + row.seatCount, 0);
  }
  for (const zone of (draft.retiredZones ?? []) as EditorZone[]) {
    rowCount += zone.rows.length;
    seatCount += zone.rows.reduce((total, row) => total + row.seatCount, 0);
  }
  return rowCount <= MAP_LIMITS.rowsTotal && seatCount <= MAP_LIMITS.seatsTotal;
}

function readMapDraft(
  eventId?: string,
  scope?: string,
  venueId?: string | null
): MapDraftEnvelope | null {
  const key = mapDraftStorageKey(eventId, scope, venueId);
  if (!key || typeof window === 'undefined') return null;
  const now = Date.now();
  pruneMapEditorStorage(now, [key, pendingRelinkStorageKey(eventId, scope, venueId)!]);
  try {
    const raw = window.sessionStorage.getItem(key);
    if (raw == null || storageBytes(raw) > MAP_DRAFT_MAX_BYTES) {
      window.sessionStorage.removeItem(key);
      return null;
    }
    const value: unknown = JSON.parse(raw);
    if (!value || typeof value !== 'object' || Array.isArray(value)) {
      window.sessionStorage.removeItem(key);
      return null;
    }
    const draft = value as Record<string, unknown>;
    const matchesTarget = eventId ? draft.eventId === eventId : draft.venueId === venueId;
    if (
      !matchesTarget ||
      draft.scope !== scope ||
      draft.schemaVersion !== MAP_DRAFT_SCHEMA_VERSION ||
      !isFreshSavedAt(draft.savedAt, now) ||
      typeof draft.venueId !== 'string' ||
      !isBoundedStoredDraft(draft) ||
      (draft.mapImageUrl != null && typeof draft.mapImageUrl !== 'string') ||
      (draft.mapImageRotation !== 0 &&
        draft.mapImageRotation !== 90 &&
        draft.mapImageRotation !== 180 &&
        draft.mapImageRotation !== 270) ||
      !isStoredExpectedVersion(draft.expectedVersion) ||
      (draft.mapVersionId != null && typeof draft.mapVersionId !== 'string') ||
      (draft.versionResourceId != null && typeof draft.versionResourceId !== 'string') ||
      (draft.versionSyncStage != null &&
        draft.versionSyncStage !== 'first-put' &&
        draft.versionSyncStage !== 'first' &&
        draft.versionSyncStage !== 'second-put' &&
        draft.versionSyncStage !== 'second-sync') ||
      (draft.eventShows != null &&
        (!Array.isArray(draft.eventShows) ||
          draft.eventShows.some(
            (show) =>
              !show ||
              typeof show.id !== 'string' ||
              (show.mapVersionId != null && typeof show.mapVersionId !== 'string')
          ))) ||
      typeof draft.mapDirty !== 'boolean'
    ) {
      window.sessionStorage.removeItem(key);
      return null;
    }
    return value as MapDraftEnvelope;
  } catch {
    window.sessionStorage.removeItem(key);
    return null;
  }
}

export interface PersistDraftResult {
  success: boolean;
  reason?: 'too-large' | 'quota';
}

export function persistMapDraft(
  eventId: string | undefined,
  scope: string | undefined,
  draft: PersistedMapDraft | null,
  venueId?: string | null
): PersistDraftResult {
  const key = mapDraftStorageKey(eventId, scope, venueId);
  if (!key || typeof window === 'undefined') return { success: true };
  const now = Date.now();
  pruneMapEditorStorage(now, [key, pendingRelinkStorageKey(eventId, scope, venueId)!]);
  try {
    if (draft === null) {
      window.sessionStorage.removeItem(key);
      return { success: true };
    }
    let payload = {
      ...draft,
      eventId,
      venueId: draft.venueId || venueId,
      scope,
      schemaVersion: MAP_DRAFT_SCHEMA_VERSION,
      savedAt: now,
    };
    let serialized = JSON.stringify(payload);

    // If payload exceeds limit and contains baselineZones, gracefully degrade
    // by omitting baseline data so the user's edits (zones) can still be saved.
    if (storageBytes(serialized) > MAP_DRAFT_MAX_BYTES && draft.baselineZones != null) {
      payload = {
        ...payload,
        baselineZones: undefined,
        baselineMapImageUrl: undefined,
        baselineMapImageRotation: undefined,
      };
      serialized = JSON.stringify(payload);
    }

    if (storageBytes(serialized) > MAP_DRAFT_MAX_BYTES) {
      // Do not silently delete an existing draft when an edit causes overflow;
      // leave storage untouched and notify the UI to warn the user.
      return { success: false, reason: 'too-large' };
    }

    try {
      window.sessionStorage.setItem(key, serialized);
      pruneMapEditorStorage(now, [key, pendingRelinkStorageKey(eventId, scope, venueId)!]);
      return { success: true };
    } catch {
      return { success: false, reason: 'quota' };
    }
  } catch {
    return { success: false, reason: 'quota' };
  }
}

function newMapVersionResourceId(): string {
  if (typeof crypto !== 'undefined' && typeof crypto.randomUUID === 'function')
    return crypto.randomUUID();
  const suffix = `${Date.now().toString(16)}${Math.random().toString(16).slice(2)}`
    .padEnd(12, '0')
    .slice(0, 12);
  return `00000000-0000-4000-8000-${suffix}`;
}

interface EditorLayout {
  zones: EditorZone[];
  bgImageUrl?: string;
  bgRotation: number;
}

interface AnchorDragState {
  clientId: string;
  vertexIndex: number;
}

// ============================================================
// Page
// ============================================================

/**
 * MapEditorPage — cài đặt sơ đồ chỗ ngồi cho ban tổ chức (Sprint 07).
 *
 * Route: /my-events/:eventId/map
 *   - Nạp event của organizer để xác định venue.
 *   - Vẽ polygon khu vực (zone) trên ảnh nền sân khấu, cấu hình loại khu vực
 *     (GA / ghế cố định), sức chứa, màu — lưu qua PUT /api/map/venues/{venueId}.
 *   - Tham chiếu PoC poC/MapEditor (Konva): draw/select/pan, wheel-zoom,
 *     anchor drag, export/import JSON, customer preview.
 */
export default function MapEditorPage() {
  const { eventId, venueId: routeVenueId } = useParams<{ eventId?: string; venueId?: string }>();
  const [searchParams] = useSearchParams();
  // ── Unified Mode State (A3 / A4) ──
  const [hasShowEditor, setHasShowEditor] = useState(false);
  const [editorMode, setEditorMode] = useState<'design' | 'tickets' | 'preview'>('design');
  // ── Studio Panel Ergonomics State (Level 2) ──
  const [copyOpen, setCopyOpen] = useState(false);
  const [switching, setSwitching] = useState(false);
  const [drawingZone, setDrawingZone] = useState<EditorZone | null>(null);
  const [exactSeatMode, setExactSeatMode] = useState(false);
  const [backgroundOpen, setBackgroundOpen] = useState(false);
  const [showDetails, setShowDetails] = useState(false);
  const reviewRef = useRef<HTMLDetailsElement>(null);
  const showRequest = useRef(0);
  const [history, setHistory] = useState<{ past: EditorLayout[]; future: EditorLayout[] }>({
    past: [],
    future: [],
  });
  const trackedLayout = useRef<EditorLayout | null>(null);
  const movingAnchor = useRef(false);
  const returnStep = searchParams.get('returnStep');
  const [isRightCollapsed, setIsRightCollapsed] = useState(false);
  const [shows, setShows] = useState<ShowEditorDto[]>([]);
  const [selectedShowId, setSelectedShowId] = useState<string | null>(null);
  const [showTickets, setShowTickets] = useState<TicketTypeDto[]>([]);
  const [serverDraftRevision, setServerDraftRevision] = useState(0);
  const [venueTemplateMap, setVenueTemplateMap] = useState<VenueMapDto | null>(null);
  interface ShowDraftCache extends EditorLayout {
    tickets?: TicketTypeDto[];
    showConfigRevision?: number;
    draftGeneration?: number;
  }
  interface PendingCommit {
    showId: string;
    expectedShowRevision: number;
    idempotencyKey: string;
    mapSnapshot: VenueMapDto;
    ticketAssignments: TicketAssignmentRequest[];
    updatedZones: EditorZone[];
    zonesFingerprint: string;
    ticketAssignmentsFingerprint: string;
  }
  interface PendingDraftCleanupTarget {
    showId: string;
    cleanBeforeConfigRevision: number;
    committedGeneration: number;
  }
  const perShowDraftsRef = useRef<Map<string, ShowDraftCache>>(new Map());
  const serverDraftRef = useRef<ServerEventDraft | null>(null);
  const pendingCommitRef = useRef<PendingCommit | null>(null);
  const [showDirty, setShowDirty] = useState(false);
  const [draftCleanupError, setDraftCleanupError] = useState<string | null>(null);
  const [draftCleanupTarget, setDraftCleanupTarget] = useState<PendingDraftCleanupTarget | null>(
    null
  );

  // Modals
  const [createShowModalOpen, setCreateShowModalOpen] = useState(false);
  const [editShowModalOpen, setEditShowModalOpen] = useState(false);
  const [createTicketModalOpen, setCreateTicketModalOpen] = useState(false);
  const [editTicketModalTarget, setEditTicketModalTarget] = useState<TicketTypeDto | null>(null);
  const [switchConfirmTargetShowId, setSwitchConfirmTargetShowId] = useState<string | null>(null);
  const [previewData, setPreviewData] = useState<ShowPreviewDto | null>(null);
  const [previewLoading, setPreviewLoading] = useState(false);
  useEffect(() => setShowDetails(false), [selectedShowId, editorMode]);

  const isDirectVenueMode = !eventId && Boolean(routeVenueId);
  // Venue templates share the drawing tools, but have no show or ticket configuration.
  const isUnifiedMode = isDirectVenueMode || hasShowEditor;
  const navigate = useNavigate();
  const toast = useToast();
  const confirm = useConfirm();

  // ── Data ──
  const [loading, setLoading] = useState(true);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [conflictMessage, setConflictMessage] = useState<string | null>(null);
  const [tokenConflict, setTokenConflict] = useState(false);
  const [eventTitle, setEventTitle] = useState('');
  const [eventStatus, setEventStatus] = useState<number | null>(null);
  const [venueId, setVenueId] = useState<string | null>(null);
  const currentVenueIdRef = useRef<string | null>(null);
  currentVenueIdRef.current = venueId;
  const [storageScope, setStorageScope] = useState<string | undefined>(undefined);
  const storageScopeRef = useRef<string | undefined>(undefined);
  storageScopeRef.current = storageScope;
  const [organizationId, setOrganizationId] = useState<string | undefined>(() =>
    getCurrentOrganizationId()
  );
  const [venueName, setVenueName] = useState('');
  /** Hạng vé của sự kiện — nguồn cho liên kết khu vực ↔ hạng vé trong editor. */
  const [eventTickets, setEventTickets] = useState<EventTicketLink[]>([]);
  const [eventShows, setEventShows] = useState<Array<{ id: string; mapVersionId?: string }>>([]);
  const [closedShowIds, setClosedShowIds] = useState<Set<string>>(new Set());
  /** Thay đổi liên kết chờ lưu. Giữ cả client id để section mới được map
   * sang ID server trước khi gọi Catalog. */
  const pendingRelinksRef = useRef<Map<string, PendingRelink>>(new Map());
  const knownSectionIdsRef = useRef<Set<string>>(new Set());
  const knownRowIdsRef = useRef<Set<string>>(new Set());
  const knownSeatIdsRef = useRef<Set<string>>(new Set());
  const stableSectionNamesRef = useRef<Map<string, string>>(new Map());
  const indexMapIds = useCallback((loadedZones: EditorZone[]) => {
    knownSectionIdsRef.current.clear();
    knownRowIdsRef.current.clear();
    knownSeatIdsRef.current.clear();
    stableSectionNamesRef.current.clear();
    for (const zone of loadedZones) {
      if (zone.id) {
        knownSectionIdsRef.current.add(mapIdKey(zone.id));
        stableSectionNamesRef.current.set(zone.name.trim().toLocaleLowerCase('vi-VN'), zone.id);
      }
      for (const row of zone.rows) {
        if (row.id) knownRowIdsRef.current.add(mapIdKey(row.id));
        for (const id of row.seatIds ?? []) {
          if (id) knownSeatIdsRef.current.add(mapIdKey(id));
        }
        for (const seat of row.seats ?? []) {
          if (seat.id) knownSeatIdsRef.current.add(mapIdKey(seat.id));
        }
      }
    }
  }, []);
  const [expectedVersion, setExpectedVersion] = useState<string | number | undefined>();
  const [mapVersionId, setMapVersionId] = useState<string | undefined>();
  const [versionSyncPending, setVersionSyncPending] = useState(false);
  const draftHydratedRef = useRef(false);
  const versionResourceIdRef = useRef<string | undefined>();
  const versionSyncStageRef = useRef<VersionSyncStage | undefined>();
  const [versionSyncStageRevision, setVersionSyncStageRevision] = useState(0);
  const setVersionSyncStage = useCallback((stage: VersionSyncStage | undefined) => {
    versionSyncStageRef.current = stage;
    setVersionSyncStageRevision((revision) => revision + 1);
  }, []);
  const retiredZonesRef = useRef<Map<string, EditorZone>>(new Map());
  const baselineZonesRef = useRef<EditorZone[]>([]);
  const baselineBgImageUrlRef = useRef<string | undefined>(undefined);
  const baselineBgRotationRef = useRef<number>(0);
  // True when a legacy draft has no stored baseline and the server revision
  // differs from the draft's: no trustworthy common ancestor exists, so the
  // 3-way merge must refuse instead of guessing.
  const baselineUnknownRef = useRef(false);
  const refreshingRevisionRef = useRef(false);
  const refreshAbortControllerRef = useRef<AbortController | null>(null);
  const refreshGenerationRef = useRef(0);
  const rebaseAbortControllerRef = useRef<AbortController | null>(null);
  const rebaseGenerationRef = useRef(0);
  const [mapLocked, setMapLocked] = useState(false);
  const [mapLockReason, setMapLockReason] = useState<string | null>(null);
  const [backgroundError, setBackgroundError] = useState<string | null>(null);
  const [draftStorageWarning, setDraftStorageWarning] = useState<string | null>(null);
  const [previewSectionId, setPreviewSectionId] = useState<string | null>(null);
  const [previewTicketId, setPreviewTicketId] = useState<string | null>(null);
  const [assignedSeatIds, setAssignedSeatIds] = useState<string[]>([]);

  useEffect(() => {
    const saveInstance = ++saveGenerationRef.current;
    const refreshInstance = ++refreshGenerationRef.current;
    const rebaseInstance = ++rebaseGenerationRef.current;
    saveAbortControllerRef.current?.abort();
    saveAbortControllerRef.current = null;
    refreshAbortControllerRef.current?.abort();
    refreshAbortControllerRef.current = null;
    rebaseAbortControllerRef.current?.abort();
    rebaseAbortControllerRef.current = null;
    setSaving(false);
    refreshingRevisionRef.current = false;
    return () => {
      // An old component instance must not finish a request and persist into
      // the next instance's sessionStorage slot.
      if (saveGenerationRef.current === saveInstance) saveGenerationRef.current += 1;
      if (refreshGenerationRef.current === refreshInstance) refreshGenerationRef.current += 1;
      if (rebaseGenerationRef.current === rebaseInstance) rebaseGenerationRef.current += 1;
      saveAbortControllerRef.current?.abort();
      saveAbortControllerRef.current = null;
      refreshAbortControllerRef.current?.abort();
      refreshAbortControllerRef.current = null;
      rebaseAbortControllerRef.current?.abort();
      rebaseAbortControllerRef.current = null;
      setSaving(false);
      refreshingRevisionRef.current = false;
    };
  }, [eventId, routeVenueId]);

  useEffect(() => {
    const onOrganizationChanged = () => setOrganizationId(getCurrentOrganizationId());
    window.addEventListener('ticketing:organization-changed', onOrganizationChanged);
    return () =>
      window.removeEventListener('ticketing:organization-changed', onOrganizationChanged);
  }, []);

  // ── Map state ──
  const [zones, setZones] = useState<EditorZone[]>([]);
  const [bgImageUrl, setBgImageUrl] = useState<string | undefined>(undefined);
  const bgImageMediaId = mediaIdFromDownloadUrl(bgImageUrl);
  const backgroundResource = useScopedMediaResource(bgImageMediaId);
  const scopedBgImageUrl = backgroundResource.url;
  /** Góc xoay ảnh nền (0|90|180|270) — tọa độ zones đã nằm trong hệ SAU xoay. */
  const [bgRotation, setBgRotation] = useState(0);
  // Latest editor state for async callbacks: edits made while a request is in
  // flight must be merged, not overwritten by a stale closure.
  const currentLayout = useMemo(
    () => ({ zones, bgImageUrl, bgRotation }),
    [zones, bgImageUrl, bgRotation]
  );
  const latestEditRef = useRef<EditorLayout>(currentLayout);
  latestEditRef.current = currentLayout;
  const [selectedClientId, setSelectedClientId] = useState<string | null>(null);
  const [tool, setTool] = useState<Tool>('select');
  const [dirty, setDirty] = useState(false);
  const [mapDirty, setMapDirty] = useState(false);
  const [saving, setSaving] = useState(false);
  const saveAbortControllerRef = useRef<AbortController | null>(null);
  const saveGenerationRef = useRef(0);

  // ── Canvas interaction ──
  const [containerEl, setContainerEl] = useState<HTMLDivElement | null>(null);
  const containerRef = useRef<HTMLDivElement | null>(null);
  const containerCallbackRef = useCallback((node: HTMLDivElement | null) => {
    containerRef.current = node;
    setContainerEl(node);
    if (node) {
      const w = node.clientWidth;
      const h = node.clientHeight;
      if (w > 0 && h > 0) {
        setContainerSize((prev) =>
          prev.width === w && prev.height === h ? prev : { width: w, height: h }
        );
      }
    }
  }, []);
  const stageRef = useRef<Konva.Stage>(null);
  const [containerSize, setContainerSize] = useState({ width: 0, height: 0 });
  const shouldRenderStage =
    (containerSize.width > 0 && containerSize.height > 0) || import.meta.env.MODE === 'test';
  const [bgImageObj, setBgImageObj] = useState<HTMLImageElement | null>(null);
  const [scale, setScale] = useState(1);
  const [fitScale, setFitScale] = useState(1);
  const [stagePos, setStagePos] = useState({ x: 0, y: 0 });
  const [tempPoints, setTempPoints] = useState<number[]>([]);
  const [cursorPos, setCursorPos] = useState<{ x: number; y: number } | null>(null);
  const spacePressedRef = useRef(false);
  const anchorDragRef = useRef<AnchorDragState | null>(null);

  // ── Misc UI ──
  const [previewMode, setPreviewMode] = useState(false);
  const [pendingFile, setPendingFile] = useState<'image' | 'json' | null>(null);
  const fileRequest = useRef(0);
  const fileInputRef = useRef<HTMLInputElement>(null);
  const importInputRef = useRef<HTMLInputElement>(null);

  // A file selected for a previous map must never update the current draft.
  useEffect(() => {
    setPendingFile(null);
    return () => {
      fileRequest.current += 1;
    };
  }, [eventId, routeVenueId, organizationId, selectedShowId]);

  const selectedZone = useMemo(
    () => zones.find((z) => z.clientId === selectedClientId) ?? null,
    [zones, selectedClientId]
  );
  const seatedZoneLabels = useMemo(() => {
    if (isUnifiedMode) return [];
    return zones
      .filter((zone) => zone.type === 1 && zone.points.length >= 6)
      .map((zone) => {
        const rows = displaySeatRows(zone);
        const seatRadius = computeSeatRadius(rows, fitScale);
        const seats = rows.flatMap((row) =>
          row.seats
            .filter((seat) => seat.positioned !== false)
            .map((seat) => ({
              rowLabel: row.label,
              seatNumber: seat.n,
              x: seat.x,
              y: seat.y,
              active: seat.active,
            }))
        );
        const rowMarkerMap = new Map<string, { yTotal: number; count: number }>();
        for (const seat of seats) {
          const marker = rowMarkerMap.get(seat.rowLabel);
          if (marker) {
            marker.yTotal += seat.y;
            marker.count += 1;
          } else {
            rowMarkerMap.set(seat.rowLabel, { yTotal: seat.y, count: 1 });
          }
        }
        const rowMarkers = [...rowMarkerMap.entries()].map(([rowLabel, marker]) => ({
          rowLabel,
          y: marker.yTotal / marker.count,
        }));
        const rightEdge = Math.max(...zone.points.filter((_, idx) => idx % 2 === 0));
        return { clientId: zone.clientId, seats, rowMarkers, rightEdge, seatRadius };
      });
  }, [zones, fitScale, isUnifiedMode]);
  const bounds = useMemo(
    () => zones.map(editorZoneBounds).filter((box) => box !== undefined),
    [zones]
  );
  const seatLayouts = useMemo(() => {
    const layouts = new Map<string, ReturnType<typeof editorSeatLayout>>();
    if (isUnifiedMode)
      for (const zone of zones) {
        if (zone.type !== 1) continue;
        layouts.set(zone.clientId, editorSeatLayout(zone, fitScale, containerSize.width < 500));
      }
    return layouts;
  }, [zones, fitScale, containerSize.width, isUnifiedMode]);
  const mixedAssignedVersions = useMemo(() => {
    const assigned = new Set(
      eventShows
        .filter((show) => !closedShowIds.has(show.id))
        .map((show) => show.mapVersionId)
        .filter((id): id is string => Boolean(id))
    );
    return assigned.size > 1;
  }, [eventShows, closedShowIds]);

  // ============================================================
  // Load event + map
  // ============================================================

  useEffect(() => {
    let cancelled = false;
    const load = async () => {
      saveGenerationRef.current += 1;
      refreshGenerationRef.current += 1;
      rebaseGenerationRef.current += 1;
      saveAbortControllerRef.current?.abort();
      saveAbortControllerRef.current = null;
      refreshAbortControllerRef.current?.abort();
      refreshAbortControllerRef.current = null;
      rebaseAbortControllerRef.current?.abort();
      rebaseAbortControllerRef.current = null;
      setSaving(false);
      refreshingRevisionRef.current = false;
      setLoading(true);
      setLoadError(null);
      setConflictMessage(null);
      setTokenConflict(false);
      setBackgroundError(null);
      setZones([]);
      setEventTickets([]);
      setEventShows([]);
      setClosedShowIds(new Set());
      setBgImageUrl(undefined);
      setBgRotation(0);
      setExpectedVersion(undefined);
      setMapVersionId(undefined);
      setVersionSyncPending(false);
      setVenueId(null);
      setStorageScope(undefined);
      setVenueName('');
      draftHydratedRef.current = false;
      setVersionSyncStage(undefined);
      versionResourceIdRef.current = undefined;
      retiredZonesRef.current.clear();
      baselineZonesRef.current = [];
      baselineBgImageUrlRef.current = undefined;
      baselineBgRotationRef.current = 0;
      baselineUnknownRef.current = false;
      setMapLocked(false);
      setMapLockReason(null);
      setDirty(false);
      setMapDirty(false);
      pendingRelinksRef.current.clear();
      indexMapIds([]);
      showRequest.current++;
      setSwitching(false);
      setHasShowEditor(false);
      setCreateShowModalOpen(false);
      setEditShowModalOpen(false);
      setCreateTicketModalOpen(false);
      setEditTicketModalTarget(null);
      setSwitchConfirmTargetShowId(null);
      setIsRightCollapsed(false);
      setPreviewMode(false);
      setDraftStorageWarning(null);
      setCopyOpen(false);
      setTool('select');
      setSelectedClientId(null);
      setTempPoints([]);
      setDrawingZone(null);
      setEditorMode('design');
      // Reset Unified Map Editor state & caches across event context switches (Issue 5)
      perShowDraftsRef.current.clear();
      serverDraftRef.current = null;
      pendingCommitRef.current = null;
      setServerDraftRevision(0);
      setShows([]);
      setSelectedShowId(null);
      setShowTickets([]);
      setShowDirty(false);
      setConflictMessage(null);
      setPreviewData(null);
      setDraftCleanupError(null);
      setDraftCleanupTarget(null);
      try {
        if (isDirectVenueMode) {
          const vid = routeVenueId!;
          currentVenueIdRef.current = vid;
          setVenueId(vid);
          let myVenues: Awaited<ReturnType<typeof catalogApi.getMyVenues>> = [];
          try {
            myVenues = await catalogApi.getMyVenues();
          } catch (err) {
            if (cancelled) return;
            setLoadError(err instanceof Error ? err.message : 'Không thể tải danh sách địa điểm.');
            return;
          }
          if (cancelled) return;
          // Địa điểm của người khác trong tổ chức chỉ để sao chép sơ đồ, không sửa sơ đồ mẫu.
          const currentVenue = myVenues.find((v) => v.id === vid && v.canEdit !== false);
          if (!currentVenue) {
            setLoadError('Bạn không có quyền quản lý địa điểm này.');
            return;
          }
          setVenueName(currentVenue.name);
          setEventTitle(currentVenue.name);
          setStorageScope('venue');
          const draft = readMapDraft(undefined, 'venue', vid);
          if (draft && draft.venueId === vid) {
            setExpectedVersion(draft.expectedVersion ?? 0);
            setBgImageUrl(draft.mapImageUrl);
            setBgRotation(draft.mapImageRotation ?? 0);
            if (draft.baselineZones) {
              baselineZonesRef.current = draft.baselineZones;
              baselineBgImageUrlRef.current = draft.baselineMapImageUrl;
              baselineBgRotationRef.current = draft.baselineMapImageRotation ?? 0;
            } else {
              // Legacy draft: the live map is only a valid ancestor when it is
              // still at the revision the draft was edited from.
              let liveForBase: VenueMapDto | null = null;
              try {
                liveForBase = await mapApi.getVenueMap(vid);
              } catch {
                liveForBase = null;
              }
              if (cancelled) return;
              if (
                liveForBase &&
                sameRevision(
                  liveForBase.version ?? liveForBase.expectedVersion ?? liveForBase.etag,
                  draft.expectedVersion
                )
              ) {
                baselineZonesRef.current = liveForBase.sections.map(sectionToEditorZone);
                baselineBgImageUrlRef.current = liveForBase.mapImageUrl;
                baselineBgRotationRef.current = liveForBase.mapImageRotation ?? 0;
              } else {
                baselineUnknownRef.current = true;
              }
            }
            updateRetiredZones(retiredZonesRef.current, draft.retiredZones ?? [], draft.zones);
            indexMapIds(baselineUnknownRef.current ? draft.zones : baselineZonesRef.current);
            setZones(draft.zones);
            setMapDirty(draft.mapDirty);
            setDirty(true);
            draftHydratedRef.current = true;
          } else {
            try {
              const map = await mapApi.getVenueMap(vid);
              if (cancelled) return;
              setExpectedVersion(map?.version ?? map?.expectedVersion ?? 0);
              if (map) {
                setBgImageUrl(map.mapImageUrl);
                setBgRotation(map.mapImageRotation ?? 0);
                const initialZones = map.sections.map(sectionToEditorZone);
                baselineZonesRef.current = initialZones;
                baselineBgImageUrlRef.current = map.mapImageUrl;
                baselineBgRotationRef.current = map.mapImageRotation ?? 0;
                indexMapIds(initialZones);
                setZones(initialZones);
              }
              draftHydratedRef.current = true;
            } catch (error) {
              if (cancelled) return;
              setLoadError(error instanceof Error ? error.message : 'Không thể tải sơ đồ mẫu.');
              return;
            }
          }
          return;
        }

        if (!eventId) throw new Error('Thiếu mã sự kiện.');
        let editorData: EventEditorDto | null = null;
        try {
          editorData = await catalogApi.getEventEditor(eventId);
        } catch {
          editorData = null;
        }

        if (editorData) {
          if (cancelled) return;
          setHasShowEditor(true);
          setEventTitle(editorData.eventTitle);
          // EventEditorDto trả status dạng chuỗi (Draft/PendingReview/Published/...).
          // Map chỉ sửa được ở Draft + PendingReview; các trạng thái còn lại phải khoá
          // ngay tại đây, vì editor API không đi qua nhánh getMyEvent bên dưới.
          const editorStatus = eventStatusNumber(editorData.eventStatus);
          setEventStatus(editorStatus);
          if (editorStatus !== 0 && editorStatus !== 1) {
            setMapLocked(true);
            setMapLockReason(MAP_READONLY_REASON);
          }
          const vid = editorData.venueId ? String(editorData.venueId) : null;
          setVenueId(vid);
          setVenueName(editorData.venueName ?? '');
          setVenueTemplateMap(editorData.venueTemplateMap ?? null);
          const loadedShows = editorData.shows ?? [];
          setShows(loadedShows);
          setServerDraftRevision(editorData.serverDraft?.revision ?? 0);

          let initialShowId: string | null = null;
          let parsedDraft: ServerEventDraft | null = null;
          if (editorData.serverDraft?.draftJson) {
            try {
              parsedDraft = JSON.parse(editorData.serverDraft.draftJson) as ServerEventDraft;
              serverDraftRef.current = parsedDraft;
            } catch {
              parsedDraft = null;
            }
          }

          const queryShowId = searchParams.get('showId');
          if (queryShowId && loadedShows.some((s) => s.showId === queryShowId)) {
            initialShowId = queryShowId;
          } else if (queryShowId) {
            throw new Error('Không tìm thấy suất diễn này. Hãy quay lại và chọn đúng ngày diễn.');
          } else if (
            parsedDraft?.selectedShowId &&
            loadedShows.some((s) => s.showId === parsedDraft.selectedShowId)
          ) {
            initialShowId = parsedDraft.selectedShowId;
          } else {
            initialShowId = loadedShows[0]?.showId ?? null;
          }
          setSelectedShowId(initialShowId);

          if (parsedDraft?.shows && typeof parsedDraft.shows === 'object') {
            for (const [sId, sData] of Object.entries(parsedDraft.shows)) {
              if (sData) {
                const showObj = loadedShows.find((s) => s.showId === sId);
                // Obsolescence check (Issue 2):
                // If show on server has already advanced past the draft's showConfigRevision,
                // this draft is stale (e.g. from failed cleanup or old session) and must NOT be restored!
                if (
                  !showObj ||
                  (sData.showConfigRevision != null &&
                    showObj.configRevision > sData.showConfigRevision)
                ) {
                  delete parsedDraft.shows[sId];
                  continue;
                }
                let mergedTickets = showObj ? [...showObj.ticketTypes] : [];
                const assignments = sData.ticketAssignments;
                if (assignments && Array.isArray(assignments)) {
                  mergedTickets = mergedTickets.map((t) => {
                    const found = assignments.find(
                      (assignment) => assignment.ticketTypeId === t.id
                    );
                    if (found) {
                      return {
                        ...t,
                        salesMode: found.salesMode ?? t.salesMode ?? TicketSalesMode.Unconfigured,
                        seatMapSectionId: found.sectionId ?? undefined,
                        capacity: found.overrideCapacity ?? t.capacity,
                      };
                    }
                    return t;
                  });
                }
                perShowDraftsRef.current.set(sId, {
                  zones: sData.zones ?? [],
                  bgImageUrl: sData.bgImageUrl,
                  bgRotation: sData.bgRotation ?? 0,
                  tickets: mergedTickets,
                });
              }
            }
          }

          const activeShow = loadedShows.find((s) => s.showId === initialShowId);
          let initialZones: EditorZone[] = [];
          let initialBgUrl: string | undefined = undefined;
          let initialBgRot = 0;
          let activeTickets: TicketTypeDto[] = activeShow?.ticketTypes ?? [];

          if (initialShowId && perShowDraftsRef.current.has(initialShowId)) {
            const cached = perShowDraftsRef.current.get(initialShowId)!;
            initialZones = cached.zones;
            initialBgUrl = cached.bgImageUrl;
            initialBgRot = cached.bgRotation;
            if (cached.tickets && cached.tickets.length > 0) {
              activeTickets = cached.tickets;
            }
          } else if (activeShow && hasShowMap(activeShow)) {
            const snapshot = await loadShowMap(activeShow);
            if (cancelled) return;
            if (!snapshot)
              throw new Error('Không tải được sơ đồ đã lưu cho suất này. Vui lòng thử lại.');
            initialZones = snapshot.sections.map(sectionToEditorZone);
            initialBgUrl = snapshot.mapImageUrl;
            initialBgRot = snapshot.mapImageRotation ?? 0;
          } else if (editorData.venueTemplateMap) {
            initialZones = editorData.venueTemplateMap.sections.map(sectionToEditorZone);
            initialBgUrl = editorData.venueTemplateMap.mapImageUrl;
            initialBgRot = editorData.venueTemplateMap.mapImageRotation ?? 0;
          }

          if (cancelled) return;
          const saved =
            !!activeShow &&
            hasShowMap(activeShow) &&
            !!initialShowId &&
            !perShowDraftsRef.current.has(initialShowId);
          const requestedMode = searchParams.get('mode');
          const canReview =
            saved &&
            activeTickets.some((t) => t.status !== 3) &&
            activeTickets.every(
              (t) => t.status === 3 || isGaMode(t.salesMode) || ticketMapped(t, initialZones)
            );
          if (
            (searchParams.get('returnStep') === '4' ||
              requestedMode === 'preview' ||
              requestedMode === 'copy') &&
            saved
          ) {
            setEditorMode(canReview ? 'preview' : 'tickets');
            if (
              requestedMode === 'copy' &&
              canReview &&
              editorStatus === 0 &&
              queryShowId === initialShowId
            )
              setCopyOpen(true);
          }
          setZones(initialZones);
          setBgImageUrl(initialBgUrl);
          setBgRotation(initialBgRot);
          baselineZonesRef.current = initialZones;

          setShowTickets(activeTickets);
          setEventTickets(
            activeTickets.map((t) => ({
              id: t.id,
              showId: t.showId,
              name: t.name,
              capacity: t.capacity,
              plannedCapacity: t.plannedCapacity,
              salesMode: t.salesMode,
              seatMapSectionId: t.seatMapSectionId ?? undefined,
              price: t.price,
              revision: t.revision,
            }))
          );

          draftHydratedRef.current = true;
          setLoading(false);
          return;
        }

        const ev = await catalogApi.getMyEvent(eventId);
        if (cancelled) return;
        const scope = mapDraftStorageScope(ev.organizerId, organizationId);
        if (!scope) throw new Error('Không xác định được tài khoản tổ chức để lưu bản nháp.');
        setStorageScope(scope);
        setEventTitle(ev.title);
        setEventStatus(ev.status);
        // ShowStatus 2/3 are Completed/Cancelled; closed shows cannot receive map assignments.
        const closedShowIdsFromServer = new Set(
          (ev.shows ?? [])
            .filter((show) => show.status === 2 || show.status === 3)
            .map((show) => show.id)
        );
        setClosedShowIds(closedShowIdsFromServer);
        const tickets: EventTicketLink[] = (ev.shows ?? [])
          .filter((show) => !closedShowIdsFromServer.has(show.id))
          .flatMap((s) =>
            (s.ticketTypes ?? [])
              .filter((t) => t.status !== 3)
              .map((t) => ({
                id: t.id,
                showId: s.id,
                mapVersionId: s.mapVersionId ?? undefined,
                name: t.name,
                capacity: Number(t.capacity) || 0,
                seatMapSectionId: t.seatMapSectionId ?? undefined,
                seatDefinitionIds: t.seatDefinitionIds?.length ? t.seatDefinitionIds : undefined,
                revision: t.revision,
              }))
          );
        setEventTickets(tickets);
        const serverShows = (ev.shows ?? []).map((show) => ({
          id: show.id,
          mapVersionId: show.mapVersionId ?? undefined,
        }));
        if (!ev.venueId) {
          setLoadError(
            ev.mode === 1
              ? 'Sự kiện trực tuyến (Online) không cần sơ đồ chỗ ngồi.'
              : 'Sự kiện chưa có địa điểm. Hãy cập nhật địa điểm trước khi thiết lập sơ đồ.'
          );
          return;
        }

        const vid = ev.venueId.toString();
        setVenueId(vid);
        const serverPending = readPendingRelinks(
          eventId,
          scope,
          new Set(tickets.map((ticket) => ticket.id))
        );
        const draft = readMapDraft(eventId, scope);
        const restoredDraft = draft?.venueId === vid ? draft : null;
        const serverShowsWithDraft = serverShows.map((show) => {
          const draftShow = restoredDraft?.eventShows?.find(
            (candidate) => candidate.id === show.id
          );
          return restoredDraft?.versionResourceId &&
            show.mapVersionId == null &&
            draftShow?.mapVersionId
            ? { ...show, mapVersionId: draftShow.mapVersionId }
            : show;
        });
        setEventShows(serverShowsWithDraft);
        const assignedVersions = new Set(
          serverShowsWithDraft
            .filter((show) => !closedShowIdsFromServer.has(show.id))
            .map((show) => show.mapVersionId)
            .filter((id): id is string => Boolean(id))
        );
        const assignedVersion = assignedVersions.size > 0 ? [...assignedVersions][0] : undefined;
        setMapVersionId(
          restoredDraft?.versionResourceId
            ? (restoredDraft.mapVersionId ?? assignedVersion)
            : assignedVersion
        );
        if (restoredDraft?.versionResourceId) {
          versionResourceIdRef.current = restoredDraft.versionResourceId;
          setVersionSyncStage(restoredDraft.versionSyncStage ?? 'first-put');
        }
        pendingRelinksRef.current = new Map(serverPending);
        if (restoredDraft) {
          for (const [ticketId, target] of restoredDraft.pendingRelinks) {
            if (!serverPending.has(ticketId)) pendingRelinksRef.current.set(ticketId, target);
          }
          for (const zone of restoredDraft.retiredZones ?? []) {
            if (zone.id) retiredZonesRef.current.set(mapIdKey(zone.id), zone);
          }
        }
        if (pendingRelinksRef.current.size > 0) {
          setEventTickets((current) =>
            current.map((ticket) => {
              const pending = pendingRelinksRef.current.get(ticket.id);
              if (!pending) return ticket;
              return {
                ...ticket,
                seatMapSectionId: pending.sectionId ?? ticket.seatMapSectionId,
                seatDefinitionIds: pending.seatDefinitionIdsSpecified
                  ? pending.seatDefinitionIds
                  : ticket.seatDefinitionIds,
                capacity: pending.capacity ?? ticket.capacity,
              };
            })
          );
        }
        try {
          const venue = ev.venueSnapshot ?? (await catalogApi.getVenue(vid));
          if (!cancelled) setVenueName(venue.name);
        } catch (error) {
          if (!cancelled)
            setLoadError(error instanceof Error ? error.message : 'Không thể tải địa điểm.');
        }

        // An assigned show version is the editing baseline. The live map is
        // still read only for its replace-all concurrency token.
        let versionMaps: Array<VenueMapDto | null> = [];
        if (assignedVersions.size > 1 && !restoredDraft?.versionResourceId) {
          versionMaps = await Promise.all(
            [...assignedVersions].map((verId) => mapApi.getMapVersion(verId).catch(() => null))
          );
          const snapshotRevisions = versionMaps.map(
            (vMap) => vMap?.version ?? vMap?.expectedVersion ?? vMap?.etag
          );
          const allMatchVenueAndRevision = versionMaps.every(
            (vMap, idx) =>
              Boolean(vMap) &&
              vMap!.venueId.toLowerCase() === vid.toLowerCase() &&
              snapshotRevisions[idx] != null &&
              String(snapshotRevisions[idx]) === String(snapshotRevisions[0]) &&
              venueSnapshotsMatch(vMap, versionMaps[0])
          );
          if (!allMatchVenueAndRevision) {
            throw new Error(
              'Các suất của sự kiện đang dùng nhiều map version; cần tải lại và đồng bộ trước khi sửa.'
            );
          }
        }
        const liveMap = await mapApi.getVenueMap(vid);
        if (versionMaps.length > 1) {
          const liveVersion = liveMap?.version ?? liveMap?.expectedVersion ?? liveMap?.etag;
          const snapshotRevision =
            versionMaps[0]?.version ?? versionMaps[0]?.expectedVersion ?? versionMaps[0]?.etag;
          if (
            (liveVersion != null && String(snapshotRevision) !== String(liveVersion)) ||
            (liveMap && !venueSnapshotsMatch(versionMaps[0], liveMap))
          ) {
            throw new Error(
              'Các suất của sự kiện đang dùng nhiều map version; cần tải lại và đồng bộ trước khi sửa.'
            );
          }
        }
        const map = assignedVersion
          ? (versionMaps[0] ??
            (restoredDraft && assignedVersions.size > 1
              ? null
              : await mapApi.getMapVersion(assignedVersion)))
          : liveMap;
        if (cancelled) return;
        if (
          assignedVersion &&
          !map &&
          !(
            restoredDraft &&
            (restoredDraft.mapDirty ||
              restoredDraft.pendingRelinks.length > 0 ||
              (restoredDraft.retiredZones?.length ?? 0) > 0)
          )
        ) {
          throw new Error('Map version của show không tồn tại hoặc snapshot không hợp lệ.');
        }
        // An assigned snapshot without a revision cannot prove whether it is
        // stale. Falling back to the live token would silently edit the live
        // map with an unverified baseline, so fail closed instead.
        if (
          assignedVersion &&
          map &&
          restoredDraft?.expectedVersion == null &&
          (map.version ?? map.expectedVersion ?? map.etag) == null
        ) {
          throw new Error(
            'Snapshot của show không có revision nên không thể kiểm tra xung đột; hãy tải lại sự kiện.'
          );
        }
        if (map || restoredDraft) {
          const loadedZones = restoredDraft?.zones ?? map!.sections.map(sectionToEditorZone);
          const mapRevision = map?.version ?? map?.expectedVersion ?? map?.etag;
          if (
            restoredDraft &&
            !restoredDraft.baselineZones &&
            (!map || !sameRevision(mapRevision, restoredDraft.expectedVersion))
          ) {
            // Legacy draft whose ancestor revision is no longer loadable.
            baselineUnknownRef.current = true;
          }
          baselineZonesRef.current =
            restoredDraft?.baselineZones ??
            (map ? map.sections.map(sectionToEditorZone) : loadedZones);
          baselineBgImageUrlRef.current =
            restoredDraft?.baselineMapImageUrl ?? map?.mapImageUrl ?? undefined;
          baselineBgRotationRef.current =
            restoredDraft?.baselineMapImageRotation ??
            (((Math.round((map?.mapImageRotation ?? 0) / 90) * 90) % 360) + 360) % 360;
          setZones(loadedZones);
          setBgImageUrl(restoredDraft?.mapImageUrl ?? map?.mapImageUrl ?? undefined);
          setBgRotation(
            restoredDraft?.mapImageRotation ??
              (((Math.round((map?.mapImageRotation ?? 0) / 90) * 90) % 360) + 360) % 360
          );
          indexMapIds(loadedZones);
          const liveToken = liveMap?.expectedVersion ?? liveMap?.version ?? liveMap?.etag;
          const snapshotToken = map?.version ?? map?.expectedVersion ?? map?.etag;
          setExpectedVersion(restoredDraft?.expectedVersion ?? snapshotToken ?? liveToken);
          if (
            restoredDraft?.expectedVersion != null &&
            liveToken != null &&
            String(restoredDraft.expectedVersion) !== String(liveToken)
          ) {
            setConflictMessage(
              'Bản nháp được tạo từ revision cũ; hãy rebase từ bản live hoặc bỏ bản nháp trước khi tiếp tục.'
            );
          } else if (
            assignedVersion &&
            snapshotToken != null &&
            liveToken != null &&
            String(snapshotToken) !== String(liveToken)
          ) {
            setConflictMessage(
              'Bản snapshot đã cũ hơn bản sơ đồ hiện tại; nếu lưu bị từ chối, hãy rebase từ bản live.'
            );
          }
          for (const [ticketId, target] of pendingRelinksRef.current) {
            if (target.sectionId || !target.sectionName) continue;
            const loaded = loadedZones.find(
              (zone) =>
                zone.name.trim().toLocaleLowerCase('vi-VN') ===
                target.sectionName!.trim().toLocaleLowerCase('vi-VN')
            );
            if (loaded?.id)
              pendingRelinksRef.current.set(ticketId, { ...target, sectionId: loaded.id });
          }
          persistPendingRelinks(eventId, scope, pendingRelinksRef.current);
        }

        // Public shows read immutable map snapshots. A draft duplicate may safely
        // edit the venue's live successor; the server blocks only legacy public
        // shows that still depend on the mutable live map.
        if (!cancelled && ev.status >= 2) {
          setMapLocked(true);
          setMapLockReason(MAP_READONLY_REASON);
        }
        setDirty(pendingRelinksRef.current.size > 0 || !!restoredDraft?.mapDirty);
        setMapDirty(!!restoredDraft?.mapDirty);
        setVersionSyncPending(
          pendingRelinksRef.current.size > 0 ||
            !!restoredDraft?.mapDirty ||
            !!restoredDraft?.versionResourceId
        );
        draftHydratedRef.current = true;
      } catch (err) {
        if (!cancelled) {
          setLoadError(err instanceof Error ? err.message : 'Không thể tải sơ đồ sự kiện.');
        }
      } finally {
        if (!cancelled) setLoading(false);
      }
    };

    void load();
    return () => {
      cancelled = true;
    };
  }, [
    eventId,
    routeVenueId,
    isDirectVenueMode,
    organizationId,
    searchParams,
    setVersionSyncStage,
    indexMapIds,
  ]);

  // Persist the complete unsaved aggregate, not only the Catalog retry queue.
  // A remount can therefore restore geometry/background and still fail safely
  // on the server concurrency token if another writer won the race.
  useEffect(() => {
    if (!draftHydratedRef.current || !venueId || !storageScope) return;
    if (!isDirectVenueMode && !eventId) return;
    if (
      !mapDirty &&
      pendingRelinksRef.current.size === 0 &&
      !versionSyncPending &&
      !versionResourceIdRef.current
    ) {
      persistMapDraft(eventId, storageScope, null, venueId);
      setDraftStorageWarning(null);
      return;
    }
    const result = persistMapDraft(
      eventId,
      storageScope,
      {
        venueId,
        zones,
        // Never persist a guessed ancestor; the next reload must stay "unknown".
        baselineZones: baselineUnknownRef.current ? undefined : baselineZonesRef.current,
        baselineMapImageUrl: baselineUnknownRef.current ? undefined : baselineBgImageUrlRef.current,
        baselineMapImageRotation: baselineUnknownRef.current
          ? undefined
          : baselineBgRotationRef.current,
        mapImageUrl: bgImageUrl,
        mapImageRotation: bgRotation,
        expectedVersion,
        mapVersionId,
        eventShows,
        versionResourceId: versionResourceIdRef.current,
        versionSyncStage: versionSyncStageRef.current,
        mapDirty,
        pendingRelinks: [...pendingRelinksRef.current.entries()],
        retiredZones: [...retiredZonesRef.current.values()],
      },
      venueId
    );
    if (!result.success) {
      setDraftStorageWarning(
        'Bản nháp vượt quá giới hạn lưu tạm của trình duyệt; chỉnh sửa hiện tại chỉ được giữ trong phiên làm việc này. Hãy lưu sơ đồ sớm để không mất thay đổi khi tải lại.'
      );
    } else {
      setDraftStorageWarning(null);
    }
  }, [
    eventId,
    storageScope,
    venueId,
    isDirectVenueMode,
    zones,
    bgImageUrl,
    bgRotation,
    expectedVersion,
    mapVersionId,
    eventShows,
    versionSyncPending,
    versionSyncStageRevision,
    mapDirty,
    dirty,
    eventTickets,
  ]);

  // ============================================================
  // Canvas sizing + background image
  // ============================================================

  useEffect(() => {
    if (!containerEl) return;

    const updateSize = () => {
      const w = containerEl.clientWidth;
      const h = containerEl.clientHeight;
      if (w > 0 && h > 0) {
        setContainerSize((prev) =>
          prev.width === w && prev.height === h ? prev : { width: w, height: h }
        );
      }
    };

    updateSize();

    let observer: ResizeObserver | null = null;
    if (typeof ResizeObserver !== 'undefined') {
      observer = new ResizeObserver((entries) => {
        for (const entry of entries) {
          if (entry.target === containerEl) {
            const cr = entry.contentRect;
            const w = Math.round(cr.width) || containerEl.clientWidth;
            const h = Math.round(cr.height) || containerEl.clientHeight;
            if (w > 0 && h > 0) {
              setContainerSize((prev) =>
                prev.width === w && prev.height === h ? prev : { width: w, height: h }
              );
            }
          }
        }
      });
      observer.observe(containerEl);
    }

    window.addEventListener('resize', updateSize);

    return () => {
      observer?.disconnect();
      window.removeEventListener('resize', updateSize);
    };
  }, [containerEl, editorMode, previewMode]);

  useEffect(() => {
    const url = bgImageMediaId ? scopedBgImageUrl : resolveMapImageUrl(bgImageUrl);
    setBgImageObj(null);
    if (bgImageMediaId && backgroundResource.status === 'error') {
      setBackgroundError(backgroundResource.error ?? 'Ảnh nền không khả dụng.');
      return;
    }
    setBackgroundError(null);
    if (!url) return;
    let cancelled = false;
    const img = new window.Image();
    img.onload = () => {
      if (!cancelled) setBgImageObj(img);
    };
    img.onerror = () => {
      if (!cancelled) {
        setBgImageObj(null);
        setBackgroundError('Ảnh nền không tải được hoặc URL đã hết hạn (404).');
      }
    };
    // Không đặt crossOrigin — xem ghi chú ở VenueSeatingMapView.
    img.src = url;
    return () => {
      cancelled = true;
    };
  }, [
    bgImageUrl,
    bgImageMediaId,
    scopedBgImageUrl,
    backgroundResource.status,
    backgroundResource.error,
  ]);

  const canvasSize = useMemo(() => {
    // Kích thước HIỆU QUẢ sau xoay: lẻ 90°/270° thì hoán đổi W/H.
    if (bgImageObj) {
      return rotatedSize(bgImageObj.width, bgImageObj.height, bgRotation);
    }
    return rotatedSize(CANVAS_FALLBACK_WIDTH, CANVAS_FALLBACK_HEIGHT, bgRotation);
  }, [bgImageObj, bgRotation]);

  const fitToScreen = useCallback(() => {
    const cw = containerSize.width;
    const ch = containerSize.height;
    if (cw <= 0 || ch <= 0) return;

    let targetW = canvasSize.width;
    let targetH = canvasSize.height;
    let targetOffsetX = 0;
    let targetOffsetY = 0;

    // Khi chưa có ảnh nền nhưng đã có các khu vực được vẽ,
    // tự động căn chỉnh và zoom theo bounding box của các khu vực thay vì khung rỗng 1200x800.
    if (!bgImageObj && bounds.length > 0) {
      let minX = Infinity;
      let minY = Infinity;
      let maxX = -Infinity;
      let maxY = -Infinity;
      for (const b of bounds) {
        minX = Math.min(minX, b.minX);
        minY = Math.min(minY, b.minY);
        maxX = Math.max(maxX, b.maxX);
        maxY = Math.max(maxY, b.maxY);
      }
      if (minX < maxX && minY < maxY) {
        const padding = isUnifiedMode ? 0 : 100;
        targetW = maxX - minX + padding * 2;
        targetH = maxY - minY + padding * 2;
        targetOffsetX = minX - padding;
        targetOffsetY = minY - padding;
      }
    }

    const stageSpace = isUnifiedMode && !bgImageObj ? 64 : 0;
    const inset = isUnifiedMode ? (cw < 500 || ch < 450 ? 24 : 64) : 48;
    const s = Math.min(
      (cw - (isUnifiedMode ? inset : 96)) / targetW,
      (ch - stageSpace - inset) / targetH,
      isUnifiedMode ? ZOOM_MAX : 2.0
    );
    const fittedScale = Math.max(ZOOM_MIN, s);
    setScale(fittedScale);
    setFitScale(fittedScale);
    setStagePos({
      x: (cw - targetW * fittedScale) / 2 - targetOffsetX * fittedScale,
      y: (ch + stageSpace - targetH * fittedScale) / 2 - targetOffsetY * fittedScale,
    });
  }, [canvasSize, containerSize, bgImageObj, bounds, isUnifiedMode]);

  const hasInitialFitRef = useRef(false);

  useEffect(() => {
    hasInitialFitRef.current = false;
  }, [
    venueId,
    selectedShowId,
    editorMode,
    containerSize.width,
    containerSize.height,
    bgImageObj,
    bgRotation,
  ]);

  useEffect(() => {
    if (loading || containerSize.width <= 0 || containerSize.height <= 0) return;
    if (!hasInitialFitRef.current) {
      hasInitialFitRef.current = true;
      fitToScreen();
    }
  }, [loading, containerSize.width, containerSize.height, selectedShowId, editorMode, fitToScreen]);

  // ============================================================
  // Zone CRUD helpers
  // ============================================================

  const markDirty = useCallback(() => {
    if (!mapLocked && !saving) {
      // A resource id is bound to the committed map payload. Rotate it when
      // editing resumes after a partial sync, but keep a resumable key so
      // mixed assignments can be reconciled on the next save.
      if (versionResourceIdRef.current) {
        versionResourceIdRef.current = newMapVersionResourceId();
        setVersionSyncStage('first-put');
      }
      setDirty(true);
      setMapDirty(true);
      pendingCommitRef.current = null;
    }
  }, [mapLocked, saving, setVersionSyncStage]);

  useEffect(() => {
    trackedLayout.current = null;
    movingAnchor.current = false;
    setHistory({ past: [], future: [] });
    setExactSeatMode(false);
    setDrawingZone(null);
    setBackgroundOpen(false);
  }, [venueId, selectedShowId]);
  useEffect(() => {
    if (!isUnifiedMode || loading || movingAnchor.current) return;
    const prev = trackedLayout.current;
    trackedLayout.current = currentLayout;
    if (!dirty) {
      setHistory({ past: [], future: [] });
      return;
    }
    if (prev && prev !== currentLayout && !saving)
      setHistory((h) => ({ past: [...h.past.slice(-29), prev], future: [] }));
  }, [isUnifiedMode, loading, currentLayout, dirty, saving]);
  const restoreLayout = (redo = false) => {
    const next = redo ? history.future[0] : history.past[history.past.length - 1];
    if (!next || mapLocked || saving) return;
    setHistory(
      redo
        ? { past: [...history.past, currentLayout], future: history.future.slice(1) }
        : { past: history.past.slice(0, -1), future: [currentLayout, ...history.future] }
    );
    // The effect will track the restored snapshot without creating a new edit.
    trackedLayout.current = null;
    if (isDirectVenueMode) {
      updateRetiredZones(retiredZonesRef.current, zones, next.zones);
    }
    if (bgImageUrl !== next.bgImageUrl) {
      setBgImageObj(null);
      setBackgroundError(null);
    }
    // An imported layout can sit entirely outside the previous viewport.
    if (
      next.zones.length !== zones.length ||
      next.zones.some((zone, i) => zone.points !== zones[i]?.points)
    ) {
      hasInitialFitRef.current = false;
    }
    setBgImageUrl(next.bgImageUrl);
    setBgRotation(next.bgRotation);
    setZones(next.zones);
    if (!next.zones.some((zone) => zone.clientId === selectedClientId)) {
      setSelectedClientId(null);
      setExactSeatMode(false);
      if (tool === 'addSeat') setTool('select');
    }
    markDirty();
  };
  const patchSelectedZone = useCallback(
    (patch: Partial<EditorZone>) => {
      if (mapLocked || saving || !selectedClientId) return;
      setZones((zs) => zs.map((z) => (z.clientId === selectedClientId ? { ...z, ...patch } : z)));
      markDirty();
    },
    [selectedClientId, markDirty, mapLocked, saving]
  );

  const deleteZone = useCallback(
    (clientId: string) => {
      if (mapLocked || saving) return;
      setZones((zs) => {
        const removed = zs.find((zone) => zone.clientId === clientId);
        if (removed?.id) retiredZonesRef.current.set(mapIdKey(removed.id), removed);
        return zs.filter((z) => z.clientId !== clientId);
      });
      setSelectedClientId((id) => (id === clientId ? null : id));
      markDirty();
    },
    [mapLocked, saving, markDirty]
  );

  const finishPolygon = useCallback(() => {
    if (mapLocked || saving) return;
    if (tempPoints.length < 6) {
      toast.error('Khu vực cần ít nhất 3 đỉnh để tạo đa giác.');
      return;
    }
    const index = zones.length;
    const draft = drawingZone ?? zoneDraft(zones, showTickets);
    if (isUnifiedMode) {
      const issues: MapValidationIssue[] = [];
      validatePolygon(tempPoints, 'zone', issues);
      if (issues.length) {
        toast.error(validationMessage(issues));
        return;
      }
      if (
        !draft.name.trim() ||
        zones.some((z) => z.name.trim().toLowerCase() === draft.name.trim().toLowerCase())
      ) {
        toast.error('Nhập tên khu vực chưa được sử dụng.');
        return;
      }
    }
    const zone: EditorZone = isUnifiedMode
      ? { ...draft, name: draft.name.trim(), clientId: nextClientId(), points: [...tempPoints] }
      : {
          clientId: nextClientId(),
          name: `Khu vực ${index + 1}`,
          type: 1,
          points: [...tempPoints],
          color: PRESET_COLORS[index % PRESET_COLORS.length],
          gaCapacity: 0,
          rows: [{ label: defaultRowLabel(0), seatCount: 100 }],
        };
    setDrawingZone(null);
    setExactSeatMode(false);
    setZones((zs) => [...zs, zone]);
    setTempPoints([]);
    setSelectedClientId(zone.clientId);
    setTool('select');
    markDirty();
    toast.success(`Đã tạo "${zone.name}"`);
  }, [
    tempPoints,
    zones,
    drawingZone,
    isUnifiedMode,
    showTickets,
    toast,
    mapLocked,
    saving,
    markDirty,
  ]);

  const cancelDrawing = useCallback(() => {
    setDrawingZone(null);
    setTempPoints([]);
    setCursorPos(null);
  }, []);

  /**
   * Xoay ảnh nền thêm 90° theo chiều kim đồng hồ. Xoay CẢ polygon của zones
   * quanh khung vẽ để vị trí tương đối giữa khu vực và ảnh giữ nguyên;
   * hệ tọa độ mới có kích thước hoán đổi (90°/270°).
   */
  const rotateBackground = useCallback(() => {
    if (mapLocked || saving || !bgImageObj) return;
    cancelDrawing();
    setTool((t) => (t === 'draw' || t === 'addSeat' ? 'select' : t));
    // Use the CURRENT effective frame height. Using the raw image height on
    // every click makes the second/third rotation drift; four 90° turns then
    // never return to the original coordinates.
    const prevH = canvasSize.height;
    setZones((zs) =>
      zs.map((z) => ({
        ...z,
        points: z.points.length >= 6 ? rotatePointsOnce(z.points, prevH) : z.points,
        // Ghế layout tay xoay cùng hệ tọa độ để giữ vị trí tương đối
        rows: z.rows.map((row) =>
          row.seats ? { ...row, seats: rotateSeatsOnce(row.seats, prevH) } : row
        ),
      }))
    );
    setBgRotation((r) => (r + 90) % 360);
    setSelectedClientId(null);
    markDirty();
  }, [mapLocked, saving, bgImageObj, canvasSize.height, cancelDrawing, markDirty]);

  /** Bật/tắt (xóa/khôi phục) một ghế — tự materialize layout trước khi sửa. */
  const toggleSeat = useCallback(
    (clientId: string, rowLabel: string, seatNumber: string) => {
      if (mapLocked || saving) return;
      setZones((zs) =>
        zs.map((z) => {
          if (z.clientId !== clientId || z.type !== 1) return z;
          const rows = materializeSeatLayout(z);
          return {
            ...z,
            rows: rows.map((row) => {
              if (row.label !== rowLabel || !row.seats) return row;
              const seats = row.seats.map((s) =>
                s.n === seatNumber ? { ...s, active: !s.active } : s
              );
              return { ...row, seatCount: seats.filter((seat) => seat.active).length, seats };
            }),
          };
        })
      );
      markDirty();
    },
    [mapLocked, saving, markDirty]
  );

  /** Thêm ghế ngoài lưới vào hàng gần điểm click nhất (chế độ addSeat). */
  const addSeatAtPointer = useCallback(
    (pos: { x: number; y: number }) => {
      if (
        mapLocked ||
        saving ||
        !selectedZone ||
        selectedZone.type !== 1 ||
        selectedZone.points.length < 6
      )
        return;
      const rows = materializeSeatLayout(selectedZone);
      const targetRows =
        rows.length > 0 ? rows : [{ label: defaultRowLabel(0), seatCount: 0, seats: [] }];
      const displayed = displaySeatRows({ ...selectedZone, rows: targetRows });

      // Chọn hàng có "tâm ghế" gần điểm click nhất
      let bestIndex = 0;
      let bestDistance = Number.POSITIVE_INFINITY;
      displayed.forEach((row, index) => {
        const positionedSeats = row.seats.filter((seat) => seat.positioned !== false);
        const centerY =
          positionedSeats.length > 0
            ? positionedSeats.reduce((sum, s) => sum + s.y, 0) / positionedSeats.length
            : pos.y;
        const distance = Math.abs(centerY - pos.y);
        if (distance < bestDistance) {
          bestDistance = distance;
          bestIndex = index;
        }
      });

      setZones((zs) =>
        zs.map((z) => {
          if (z.clientId !== selectedZone.clientId) return z;
          return {
            ...z,
            rows: targetRows.map((row, index) => {
              if (index !== bestIndex) return row;
              const seats = [...(row.seats ?? [])];
              seats.push({
                n: nextSeatNumber(row),
                x: pos.x,
                y: pos.y,
                active: true,
                positioned: true,
              });
              return { ...row, seatCount: seats.filter((seat) => seat.active).length, seats };
            }),
          };
        })
      );
      markDirty();
    },
    [selectedZone, mapLocked, saving, markDirty]
  );

  /** Cập nhật liên kết hạng vé ↔ khu vực trong state chờ (lưu cùng lúc với sơ đồ). */
  const relinkTicket = useCallback(
    (
      ticketId: string,
      sectionId: string | undefined,
      sectionClientId?: string,
      sectionName?: string,
      seatDefinitionIds?: string[],
      seatDefinitionIdsSpecified?: boolean
    ) => {
      if (mapLocked || saving) return;
      const current = eventTickets.find((ticket) => ticket.id === ticketId);
      const previous = pendingRelinksRef.current.get(ticketId);
      const nextCapacity =
        seatDefinitionIdsSpecified && seatDefinitionIds && seatDefinitionIds.length > 0
          ? seatDefinitionIds.length
          : current?.capacity;
      pendingRelinksRef.current.set(ticketId, {
        sectionId,
        sectionClientId,
        sectionName,
        fromSectionId: previous?.fromSectionId ?? current?.seatMapSectionId,
        ...(seatDefinitionIdsSpecified
          ? {
              seatDefinitionIds,
              seatDefinitionIdsSpecified: true,
              capacity: nextCapacity,
            }
          : {}),
      });
      persistPendingRelinks(eventId, storageScope, pendingRelinksRef.current);
      setEventTickets((ts) =>
        ts.map((t) =>
          t.id === ticketId
            ? {
                ...t,
                seatMapSectionId: sectionId,
                ...(seatDefinitionIdsSpecified
                  ? {
                      seatDefinitionIds,
                      capacity: nextCapacity ?? t.capacity,
                    }
                  : {}),
              }
            : t
        )
      );
      setDirty(true);
    },
    [eventId, storageScope, mapLocked, saving, eventTickets]
  );

  // ============================================================
  // Rows editor helpers
  // ============================================================

  const addRow = useCallback(() => {
    if (!selectedZone || selectedZone.type !== 1) return;
    const label = defaultRowLabel(selectedZone.rows.length);
    patchSelectedZone({ rows: [...selectedZone.rows, { label, seatCount: 100 }] });
  }, [selectedZone, patchSelectedZone]);

  const patchRow = useCallback(
    (index: number, patch: Partial<EditorZone['rows'][number]>) => {
      if (!selectedZone) return;
      patchSelectedZone({
        rows: selectedZone.rows.map((row, i) => (i === index ? { ...row, ...patch } : row)),
      });
    },
    [selectedZone, patchSelectedZone]
  );

  const removeRow = useCallback(
    (index: number) => {
      if (!selectedZone) return;
      patchSelectedZone({ rows: selectedZone.rows.filter((_, i) => i !== index) });
    },
    [selectedZone, patchSelectedZone]
  );

  // ============================================================
  // Background image upload
  // ============================================================

  const handleBgFile = useCallback(
    async (file: File) => {
      if (mapLocked || saving) {
        toast.error(mapLockReason ?? 'Sơ đồ đang bất biến, không thể đổi ảnh nền.');
        return;
      }
      const request = ++fileRequest.current;
      setPendingFile('image');
      setBackgroundError(null);
      try {
        const asset = await uploadMediaFile(file, 'MapDefinition', venueId ?? undefined, eventId);
        if (request !== fileRequest.current) return;
        setBgImageObj(null);
        setBgImageUrl(`/api/media/${asset.id}/download`);
        markDirty();
        toast.success('Tải ảnh mặt bằng thành công!');
      } catch (err) {
        if (request !== fileRequest.current) return;
        const message = err instanceof Error ? err.message : 'Upload ảnh thất bại!';
        setBackgroundError(message);
        toast.error(message);
      } finally {
        if (request === fileRequest.current) setPendingFile(null);
      }
    },
    [mapLocked, mapLockReason, saving, toast, markDirty, venueId, eventId]
  );

  // ============================================================
  // Save / Export / Import
  // ============================================================

  /**
   * Áp dụng pendingRelinks lên danh sách ticket hiện hành để tính toán
   * (state eventTickets đã optimistic, hàm này dùng cho validation).
   */
  const effectiveSectionOf = useCallback(
    (ticket: EventTicketLink): string | undefined => {
      const pending = pendingRelinksRef.current.get(ticket.id);
      if (!pending) return ticket.seatMapSectionId;
      if (pending.sectionId || pending.sectionClientId)
        return pending.sectionId ?? pending.sectionClientId;
      if (!pending.sectionName) return ticket.seatMapSectionId;
      const targetZone = zones.find(
        (zone) =>
          zone.name.trim().toLocaleLowerCase('vi-VN') ===
          pending.sectionName!.trim().toLocaleLowerCase('vi-VN')
      );
      return targetZone?.id ?? targetZone?.clientId;
    },
    [zones]
  );

  /** Retry only Catalog links. The optional response is used after a map PUT to
   * resolve new client sections; an already resolved queue is safe to retry
   * without touching MapDefinition again. */
  const runPendingRelinks = useCallback(
    async (
      submittedZones: EditorZone[],
      savedSections?: MapSectionDto[],
      signal?: AbortSignal
    ): Promise<string[]> => {
      const normalizeName = (value: string) => value.trim().toLocaleLowerCase('vi-VN');
      const savedByName = new Map(
        (savedSections ?? []).map((section) => [normalizeName(section.name), section.id])
      );
      const resolveSavedId = (target: PendingRelink): string | undefined => {
        if (target.sectionId) {
          if (!savedSections) return target.sectionId;
          return savedSections.find(
            (section) =>
              section.id === target.sectionId ||
              section.id.toLowerCase() === target.sectionId!.toLowerCase()
          )?.id;
        }
        if (!target.sectionClientId) return undefined;
        const submitted = submittedZones.find((zone) => zone.clientId === target.sectionClientId);
        if (submitted) {
          if (!savedSections) return submitted.id;
          if (submitted.id) {
            const byId = savedSections.find(
              (section) =>
                section.id === submitted.id ||
                section.id.toLowerCase() === submitted.id!.toLowerCase()
            );
            if (byId) return byId.id;
          }
          return savedByName.get(normalizeName(submitted.name));
        }
        if (!savedSections) {
          return target.sectionName
            ? submittedZones.find(
                (zone) => normalizeName(zone.name) === normalizeName(target.sectionName!)
              )?.id
            : undefined;
        }
        return target.sectionName ? savedByName.get(normalizeName(target.sectionName)) : undefined;
      };

      const failures: string[] = [];
      for (const [ticketId, target] of [...pendingRelinksRef.current.entries()]) {
        signal?.throwIfAborted();
        const ticket = eventTickets.find((candidate) => candidate.id === ticketId);
        const seatMapSectionId = resolveSavedId(target);
        const isClear =
          target.sectionId === undefined &&
          target.sectionClientId === undefined &&
          target.sectionName === undefined;
        if (!isClear && !seatMapSectionId) {
          failures.push(ticket?.name ?? ticketId);
          continue;
        }
        if (!ticket) {
          failures.push(ticketId);
          continue;
        }
        const expectedRevision = ticket.revision;
        if (expectedRevision === undefined) {
          failures.push(`${ticket.name}: thiếu revision; hãy tải lại hạng vé.`);
          continue;
        }
        if (!isClear)
          pendingRelinksRef.current.set(ticketId, { ...target, sectionId: seatMapSectionId });
        try {
          const updated = await catalogApi.updateTicketType(
            ticketId,
            {
              seatMapSectionSpecified: true,
              seatMapSectionId,
              expectedRevision,
              ...(target.seatDefinitionIdsSpecified
                ? {
                    seatDefinitionIds: target.seatDefinitionIds ?? [],
                    seatDefinitionIdsSpecified: true,
                    capacity:
                      target.capacity ??
                      (target.seatDefinitionIds?.length
                        ? target.seatDefinitionIds.length
                        : ticket.capacity),
                  }
                : isClear
                  ? {
                      seatDefinitionIds: [],
                      seatDefinitionIdsSpecified: true,
                    }
                  : {}),
            },
            signal
          );
          const returnedSection = updated?.seatMapSectionId ?? undefined;
          if (
            !updated ||
            updated.id !== ticketId ||
            updated.showId !== ticket.showId ||
            (returnedSection ?? '').toLowerCase() !== (seatMapSectionId ?? '').toLowerCase()
          ) {
            throw new Error(
              'Phản hồi Catalog không khớp liên kết yêu cầu; liên kết vẫn được giữ để thử lại.'
            );
          }
          setEventTickets((current) =>
            current.map((candidate) =>
              candidate.id === ticketId
                ? {
                    ...candidate,
                    ...updated,
                    showId: updated.showId ?? candidate.showId,
                    seatDefinitionIds: updated.seatDefinitionIds?.length
                      ? updated.seatDefinitionIds
                      : undefined,
                  }
                : candidate
            )
          );
          pendingRelinksRef.current.delete(ticketId);
          persistPendingRelinks(eventId, storageScope, pendingRelinksRef.current);
        } catch (error) {
          if (signal?.aborted) throw error;
          const reason = error instanceof Error ? error.message : 'lỗi không xác định';
          failures.push(`${ticket.name}: ${reason}`);
          pendingRelinksRef.current.set(
            ticketId,
            isClear
              ? { fromSectionId: target.fromSectionId }
              : { ...target, sectionId: seatMapSectionId }
          );
          persistPendingRelinks(eventId, storageScope, pendingRelinksRef.current);
        }
      }
      return failures;
    },
    [eventId, storageScope, eventTickets]
  );

  const syncAssignedMapVersion = useCallback(
    async (liveVersion?: string | number, signal?: AbortSignal) => {
      if (!venueId) return mapVersionId;
      signal?.throwIfAborted();
      const syncableShows = eventShows.filter((show) => !closedShowIds.has(show.id));
      if (syncableShows.length === 0) {
        setVersionSyncPending(false);
        return mapVersionId;
      }
      const resourceId = versionResourceIdRef.current ?? newMapVersionResourceId();
      versionResourceIdRef.current = resourceId;
      setVersionSyncPending(true);
      const version = await mapApi.createMapVersion(
        venueId,
        resourceId,
        liveVersion ?? expectedVersion,
        signal
      );
      signal?.throwIfAborted();
      setMapVersionId(version.versionId);
      const nextShows = eventShows.map((show) => ({ ...show }));
      for (const show of nextShows) {
        if (closedShowIds.has(show.id)) continue;
        if (show.mapVersionId === version.versionId) continue;
        const assigned = await catalogApi.assignMapVersion(show.id, version.versionId, signal);
        signal?.throwIfAborted();
        if (assigned.mapVersionId !== version.versionId) {
          throw new Error('Catalog chưa xác nhận map version mới cho show.');
        }
        show.mapVersionId = version.versionId;
        setEventShows(nextShows);
      }
      setEventShows(nextShows);
      setVersionSyncPending(false);
      // Keep the operation id until the whole save/relink sequence succeeds.
      // A retry must replay this snapshot instead of creating a new version.
      return version.versionId;
    },
    [eventShows, closedShowIds, mapVersionId, expectedVersion, venueId]
  );

  const refreshRevisionAndKeepEdits = useCallback(async () => {
    if (!venueId || refreshingRevisionRef.current) return;
    const targetVenueId = venueId;
    if (baselineUnknownRef.current) {
      setConflictMessage(
        'Bản nháp được tạo từ phiên bản cũ không còn lưu bản gốc, nên không thể tự động hợp nhất an toàn. Hãy chọn "Rebase từ live" hoặc "Tải bản mới & bỏ nháp".'
      );
      toast.error('Không xác định được bản gốc của bản nháp; không thể tự hợp nhất.');
      return;
    }
    const generation = ++refreshGenerationRef.current;
    refreshAbortControllerRef.current?.abort();
    const controller = new AbortController();
    refreshAbortControllerRef.current = controller;
    const signal = controller.signal;
    const isCurrentRefresh = () =>
      refreshGenerationRef.current === generation &&
      refreshAbortControllerRef.current === controller &&
      !signal.aborted;

    refreshingRevisionRef.current = true;
    try {
      const live = await mapApi.getVenueMap(targetVenueId, signal);
      signal.throwIfAborted();
      if (!isCurrentRefresh() || currentVenueIdRef.current !== targetVenueId) return;
      if (live) {
        // Read local state after the await: edits made while waiting are part of "local".
        const { zones, bgImageUrl, bgRotation } = latestEditRef.current;
        const liveZones = live.sections.map(sectionToEditorZone);
        const normalizeName = (value: string) => value.trim().toLocaleLowerCase('vi-VN');
        const baselineZones = baselineZonesRef.current;
        const baseById = new Map(
          baselineZones.flatMap((z) => (z.id ? [[mapIdKey(z.id), z] as const] : []))
        );
        const baseByName = new Map(baselineZones.map((z) => [normalizeName(z.name), z] as const));
        const liveById = new Map(
          liveZones.flatMap((z) => (z.id ? [[mapIdKey(z.id), z] as const] : []))
        );
        const liveByName = new Map(liveZones.map((z) => [normalizeName(z.name), z] as const));

        const baseImg = baselineBgImageUrlRef.current ?? undefined;
        const localImg = bgImageUrl ?? undefined;
        const liveImg = live.mapImageUrl ?? undefined;
        const localImgChanged = localImg !== baseImg;
        const serverImgChanged = liveImg !== baseImg;

        const baseRot = baselineBgRotationRef.current ?? 0;
        const localRot = bgRotation ?? 0;
        const liveRot = live.mapImageRotation ?? 0;
        const localRotChanged = localRot !== baseRot;
        const serverRotChanged = liveRot !== baseRot;

        let hasFieldConflict =
          (localImgChanged && serverImgChanged && localImg !== liveImg) ||
          (localRotChanged && serverRotChanged && localRot !== liveRot);

        const retiredIds = new Set(retiredZonesRef.current.keys());
        const mergedLocalZones: EditorZone[] = [];

        for (const localZone of zones) {
          const idKey = localZone.id && mapIdKey(localZone.id);
          const nameKey = normalizeName(localZone.name);
          const baseZone = idKey ? baseById.get(idKey) : baseByName.get(nameKey);
          const serverZone = idKey ? liveById.get(idKey) : liveByName.get(nameKey);
          const localChanged =
            !baseZone || editorZoneSignature(localZone) !== editorZoneSignature(baseZone);

          if (!serverZone) {
            if (!baseZone) {
              mergedLocalZones.push(localZone);
            } else if (localChanged) {
              hasFieldConflict = true;
            }
            continue;
          }

          if (!baseZone) {
            if (editorZoneSignature(localZone) !== editorZoneSignature(serverZone)) {
              hasFieldConflict = true;
            }
            mergedLocalZones.push(localZone);
            continue;
          }

          const { merged, hasConflict } = mergeZoneThreeWay(baseZone, localZone, serverZone);
          if (hasConflict) {
            hasFieldConflict = true;
          }
          mergedLocalZones.push(merged);
        }

        for (const retiredId of retiredIds) {
          const baseZone = baseById.get(retiredId);
          const serverZone = liveById.get(retiredId);
          if (
            baseZone &&
            serverZone &&
            editorZoneSignature(serverZone) !== editorZoneSignature(baseZone)
          ) {
            hasFieldConflict = true;
          }
        }

        const mergedIds = new Set(mergedLocalZones.flatMap((z) => (z.id ? [mapIdKey(z.id)] : [])));
        const mergedNames = new Set(mergedLocalZones.map((z) => normalizeName(z.name)));
        const concurrentServerZones = liveZones.filter((lz) => {
          const idKey = lz.id && mapIdKey(lz.id);
          const nameKey = normalizeName(lz.name);
          if (idKey) {
            if (mergedIds.has(idKey) || retiredIds.has(idKey) || baseById.has(idKey)) return false;
            if (mergedNames.has(nameKey)) {
              hasFieldConflict = true;
              return false;
            }
            return true;
          }
          if (mergedNames.has(nameKey) || baseByName.has(nameKey)) return false;
          return true;
        });

        if (hasFieldConflict) {
          setTokenConflict(true);
          setConflictMessage(
            'Không thể tự động hợp nhất vì cùng một thuộc tính hoặc khu vực đã bị sửa bởi cả hai phía. Hãy chọn "Rebase từ live" hoặc "Tải bản mới & bỏ nháp".'
          );
          toast.error('Xung đột trực tiếp trên cùng thuộc tính/khu vực; không thể tự hợp nhất.');
          return;
        }

        const nextZones =
          concurrentServerZones.length > 0
            ? [...mergedLocalZones, ...concurrentServerZones]
            : mergedLocalZones;
        const nextBgImageUrl = localImgChanged ? localImg : liveImg;
        const nextBgRotation = localRotChanged ? localRot : liveRot;

        indexMapIds(liveZones);
        // Undo cannot restore a snapshot from before a server-side merge.
        trackedLayout.current = null;
        setHistory({ past: [], future: [] });
        setZones(nextZones);
        setBgImageUrl(nextBgImageUrl);
        setBgRotation(nextBgRotation);
        baselineZonesRef.current = liveZones;
        baselineBgImageUrlRef.current = liveImg;
        baselineBgRotationRef.current = liveRot;
        setExpectedVersion(live.version ?? live.expectedVersion);
        setTokenConflict(false);
        setConflictMessage(null);
        toast.info(
          'Đã cập nhật revision mới từ server. Bản chỉnh sửa của bạn được giữ nguyên; bạn có thể bấm Lưu.'
        );
      }
    } catch {
      if (!signal.aborted && isCurrentRefresh() && currentVenueIdRef.current === targetVenueId) {
        toast.error('Không thể tải revision mới từ server.');
      }
    } finally {
      if (isCurrentRefresh()) refreshingRevisionRef.current = false;
      if (refreshAbortControllerRef.current === controller)
        refreshAbortControllerRef.current = null;
    }
  }, [venueId, toast, indexMapIds]);

  // ── Unified Editor Handlers (A4) ──
  const applyShow = useCallback(
    async (targetShowId: string, discardCurrent = false, targetShowDto?: ShowEditorDto) => {
      pendingCommitRef.current = null;
      if (selectedShowId) {
        if (discardCurrent) {
          perShowDraftsRef.current.delete(selectedShowId);
        } else if (dirty || showDirty || perShowDraftsRef.current.has(selectedShowId)) {
          const curShow = shows.find((s) => s.showId === selectedShowId);
          perShowDraftsRef.current.set(selectedShowId, {
            zones,
            bgImageUrl,
            bgRotation,
            tickets: showTickets,
            showConfigRevision: curShow?.configRevision ?? 1,
            draftGeneration: Date.now(),
          });
        }
      }

      const request = ++showRequest.current;
      const targetShow = targetShowDto || shows.find((s) => s.showId === targetShowId);
      if (!targetShow) return;

      let nextZones: EditorZone[] = [];
      let nextBgImageUrl: string | undefined = undefined;
      let nextBgRotation = 0;
      let nextTickets: TicketTypeDto[] = targetShow.ticketTypes ?? [];

      if (perShowDraftsRef.current.has(targetShowId)) {
        const cached = perShowDraftsRef.current.get(targetShowId)!;
        nextZones = cached.zones;
        nextBgImageUrl = cached.bgImageUrl;
        nextBgRotation = cached.bgRotation;
        if (cached.tickets) {
          nextTickets = cached.tickets;
        }
      } else if (hasShowMap(targetShow)) {
        try {
          setSwitching(true);
          const snapshot = await loadShowMap(targetShow);
          if (request !== showRequest.current) return;
          if (!snapshot) throw new Error('Không tìm thấy sơ đồ suất diễn.');
          nextZones = snapshot.sections.map(sectionToEditorZone);
          nextBgImageUrl = snapshot.mapImageUrl;
          nextBgRotation = snapshot.mapImageRotation ?? 0;
        } catch {
          if (request === showRequest.current)
            setConflictMessage(
              'Không tải được sơ đồ của suất đã chọn. Bạn vẫn đang xem suất trước.'
            );
          return;
        } finally {
          if (request === showRequest.current) setSwitching(false);
        }
      } else if (venueTemplateMap) {
        nextZones = venueTemplateMap.sections.map(sectionToEditorZone);
        nextBgImageUrl = venueTemplateMap.mapImageUrl;
        nextBgRotation = venueTemplateMap.mapImageRotation ?? 0;
      }

      setZones(nextZones);
      setBgImageUrl(nextBgImageUrl);
      setBgRotation(nextBgRotation);
      baselineZonesRef.current = nextZones;

      setPreviewData(null);
      setTool('select');
      setCursorPos(null);
      setTempPoints([]);
      if (editorMode === 'preview') {
        if (!hasShowMap(targetShow)) setEditorMode('design');
        else if (
          nextTickets.some(
            (t) => t.status !== 3 && !isGaMode(t.salesMode) && !ticketMapped(t, nextZones)
          )
        )
          setEditorMode('tickets');
      }
      setSelectedShowId(targetShowId);
      setShowTickets(nextTickets);
      setEventTickets(
        nextTickets.map((t) => ({
          id: t.id,
          showId: t.showId,
          name: t.name,
          capacity: t.capacity,
          plannedCapacity: t.plannedCapacity,
          salesMode: t.salesMode,
          seatMapSectionId: t.seatMapSectionId ?? undefined,
          price: t.price,
          revision: t.revision,
        }))
      );
      setSelectedClientId(null);
      setDirty(false);
      setShowDirty(false);
      setConflictMessage(null);
    },
    [
      selectedShowId,
      zones,
      bgImageUrl,
      bgRotation,
      showTickets,
      shows,
      venueTemplateMap,
      dirty,
      showDirty,
      editorMode,
    ]
  );

  const handleSelectShow = useCallback(
    (targetShowId: string) => {
      if (dirty || showDirty) {
        setSwitchConfirmTargetShowId(targetShowId);
        return;
      }
      void applyShow(targetShowId);
    },
    [dirty, showDirty, applyShow]
  );

  const handleSaveDraft = useCallback(async (): Promise<boolean> => {
    if (!eventId) return false;
    setSaving(true);
    try {
      const draftGen = Date.now();
      if (selectedShowId) {
        const curShow = shows.find((s) => s.showId === selectedShowId);
        perShowDraftsRef.current.set(selectedShowId, {
          zones,
          bgImageUrl,
          bgRotation,
          tickets: showTickets,
          showConfigRevision: curShow?.configRevision ?? 1,
          draftGeneration: draftGen,
        });
      }

      // Preserve previously drafted shows that were not discarded
      const showsDraftRecord: Record<string, ServerShowDraft> = {};
      if (serverDraftRef.current?.shows && typeof serverDraftRef.current.shows === 'object') {
        Object.assign(showsDraftRecord, serverDraftRef.current.shows);
      }

      // Only draft shows that are in perShowDraftsRef (opened/edited)
      for (const [sId, sCache] of perShowDraftsRef.current.entries()) {
        const sTickets = sCache.tickets ?? [];
        const sObj = shows.find((s) => s.showId === sId);
        showsDraftRecord[sId] = {
          showConfigRevision: sObj?.configRevision ?? sCache.showConfigRevision ?? 1,
          draftGeneration: sCache.draftGeneration ?? draftGen,
          zones: sCache.zones,
          bgImageUrl: sCache.bgImageUrl,
          bgRotation: sCache.bgRotation ?? 0,
          ticketAssignments: sTickets.map((t) => ({
            ticketTypeId: t.id,
            salesMode:
              t.salesMode ??
              (t.seatMapSectionId ? TicketSalesMode.Mapped : TicketSalesMode.Unconfigured),
            sectionId: t.seatMapSectionId ?? null,
            overrideCapacity: isGaMode(t.salesMode) ? t.capacity : null,
          })),
        };
      }

      const draftJsonObj = {
        selectedShowId,
        shows: showsDraftRecord,
      };
      const draftJson = JSON.stringify(draftJsonObj);

      if (new TextEncoder().encode(draftJson).byteLength > 5 * 1024 * 1024) {
        toast.error('Kích thước bản nháp vượt quá giới hạn 5 MB.');
        return false;
      }

      const res = await catalogApi.saveEventDraft(eventId, {
        expectedRevision: serverDraftRevision,
        schemaVersion: 1,
        draftJson,
      });

      serverDraftRef.current = draftJsonObj;
      setServerDraftRevision(res.revision);
      setDirty(false);
      setShowDirty(false);
      setConflictMessage(null);

      // If the show that had a failed cleanup was just drafted with a new revision, clear the cleanup target!
      if (draftCleanupTarget && showsDraftRecord[draftCleanupTarget.showId]) {
        const savedDraft = showsDraftRecord[draftCleanupTarget.showId];
        if ((savedDraft.showConfigRevision ?? 0) >= draftCleanupTarget.cleanBeforeConfigRevision) {
          setDraftCleanupTarget(null);
          setDraftCleanupError(null);
        }
      }

      toast.success('Đã lưu bản nháp lên máy chủ.');
      return true;
    } catch (err: unknown) {
      if (err instanceof ApiError && err.status === 409) {
        setConflictMessage(
          'Bản nháp đã bị cập nhật bởi phiên khác. Bản sửa hiện tại được giữ nguyên; hãy lưu lại khi sẵn sàng.'
        );
      } else {
        toast.error(err instanceof Error ? err.message : 'Không thể lưu bản nháp.');
      }
      return false;
    } finally {
      setSaving(false);
    }
  }, [
    eventId,
    selectedShowId,
    shows,
    zones,
    bgImageUrl,
    bgRotation,
    showTickets,
    serverDraftRevision,
    draftCleanupTarget,
    toast,
  ]);

  const handleSaveShowConfiguration = useCallback(
    async (showPreview = false) => {
      if (!eventId || !selectedShowId || !venueId) return;
      const currentShow = shows.find((s) => s.showId === selectedShowId);
      if (!currentShow) return;

      // Filter out closed tickets (status === 3)
      const activeTickets = showTickets.filter((t) => t.status !== 3);

      // A map commit assigns every active seat, unlike a seat selection in the event form.
      const changes: string[] = [];
      for (const zone of zones) {
        if (zone.type !== 1) continue;
        const ticket = ticketForZone(zone, activeTickets);
        const original = ticketForZone(zone, currentShow.ticketTypes);
        if (!ticket || !original || ticket.id !== original.id) continue;
        const allocated = original.seatDefinitionIds?.length || original.capacity;
        const capacity = zoneSeatCapacity(zone);
        const previous = currentShow.showMap?.sections.find((s) => s.id === zone.id);
        if (allocated < capacity || (previous && allocated < previous.seatCount)) {
          changes.push(
            `“${ticket.name}” đang gắn ${allocated} ghế, sau khi lưu sẽ gắn ${capacity} ghế`
          );
        }
      }
      if (
        changes.length &&
        !(await confirm({
          title: 'Gắn vé cho toàn bộ ghế trong khu?',
          description: `Hệ thống sẽ thay lựa chọn ghế hiện tại bằng tất cả ghế đang hoạt động trong khu. ${changes.join('. ')}. Chọn Hủy để giữ nguyên các ghế đã chọn.`,
          confirmLabel: 'Gắn tất cả và lưu',
          cancelLabel: 'Hủy',
        }))
      )
        return;

      setSaving(true);
      try {
        let idempotencyKey: string;
        let validSnapshot: VenueMapDto;
        let updatedZones: EditorZone[];
        let ticketAssignments: TicketAssignmentRequest[];

        const currentTicketAssignments: TicketAssignmentRequest[] = activeTickets.map((t) => {
          const isMapped = isMappedMode(t.salesMode);
          const isGa = isGaMode(t.salesMode);
          return {
            ticketTypeId: t.id,
            salesMode: isMapped
              ? TicketSalesMode.Mapped
              : isGa
                ? TicketSalesMode.GeneralAdmission
                : TicketSalesMode.Unconfigured,
            sectionId: isMapped && t.seatMapSectionId ? t.seatMapSectionId : null,
            overrideCapacity: isGa ? t.capacity : null,
          };
        });

        const currentZonesFingerprint = JSON.stringify(zones);
        const currentTicketsFingerprint = JSON.stringify(currentTicketAssignments);

        // Issue 1: Retain payload, IDs, and idempotencyKey across save retries ONLY if map & tickets have NOT been modified
        const canReusePendingCommit = Boolean(
          pendingCommitRef.current &&
          pendingCommitRef.current.showId === selectedShowId &&
          pendingCommitRef.current.expectedShowRevision === currentShow.configRevision &&
          pendingCommitRef.current.zonesFingerprint === currentZonesFingerprint &&
          pendingCommitRef.current.ticketAssignmentsFingerprint === currentTicketsFingerprint
        );

        if (canReusePendingCommit && pendingCommitRef.current) {
          idempotencyKey = pendingCommitRef.current.idempotencyKey;
          validSnapshot = pendingCommitRef.current.mapSnapshot;
          updatedZones = pendingCommitRef.current.updatedZones;
          ticketAssignments = pendingCommitRef.current.ticketAssignments;
        } else {
          idempotencyKey = crypto.randomUUID();
          const snapshotRes = editorZonesToSnapshot(venueId, bgImageUrl, bgRotation, zones);
          validSnapshot = snapshotRes.snapshot;
          updatedZones = snapshotRes.updatedZones;

          // Immediately update local zones state with GUID-assigned zones so IDs are stable
          setZones(updatedZones);
          baselineZonesRef.current = updatedZones;

          const sectionIdMap = new Map<string, string>();
          for (let i = 0; i < zones.length; i++) {
            const oldId = zones[i].id;
            const oldClientId = zones[i].clientId;
            const newId = updatedZones[i].id;
            if (oldId && newId) sectionIdMap.set(oldId, newId);
            if (oldClientId && newId) sectionIdMap.set(oldClientId, newId);
            if (newId) sectionIdMap.set(newId, newId);
          }

          ticketAssignments = activeTickets.map((t) => {
            const isMapped = isMappedMode(t.salesMode);
            const isGa = isGaMode(t.salesMode);
            let resolvedSectionId: string | null = null;
            if (isMapped && t.seatMapSectionId) {
              resolvedSectionId = sectionIdMap.get(t.seatMapSectionId) ?? t.seatMapSectionId;
            }
            return {
              ticketTypeId: t.id,
              salesMode: isMapped
                ? TicketSalesMode.Mapped
                : isGa
                  ? TicketSalesMode.GeneralAdmission
                  : TicketSalesMode.Unconfigured,
              sectionId: resolvedSectionId,
              overrideCapacity: isGa ? t.capacity : null,
            };
          });

          pendingCommitRef.current = {
            showId: selectedShowId,
            expectedShowRevision: currentShow.configRevision,
            idempotencyKey,
            mapSnapshot: validSnapshot,
            ticketAssignments,
            updatedZones,
            zonesFingerprint: JSON.stringify(updatedZones),
            ticketAssignmentsFingerprint: currentTicketsFingerprint,
          };
        }

        const res = await catalogApi.saveShowConfiguration(selectedShowId, {
          expectedShowRevision: currentShow.configRevision,
          idempotencyKey,
          mapSnapshot: validSnapshot,
          ticketAssignments,
        });

        // Clear pending commit on success
        pendingCommitRef.current = null;

        // Update local zones state with GUID-assigned zones
        setZones(updatedZones);
        baselineZonesRef.current = updatedZones;

        const savedShow = { ...committedShow(currentShow, res), showMap: validSnapshot };
        // The commit returns counts only. Replace any earlier subset with the committed seats.
        savedShow.ticketTypes = savedShow.ticketTypes.map((ticket) => {
          if (ticket.status === 3) return ticket;
          const section = validSnapshot.sections.find((s) => s.id === ticket.seatMapSectionId);
          const seatDefinitionIds = section?.rows.flatMap((row) =>
            (row.seats ?? []).filter((seat) => seat.isActive).map((seat) => seat.id)
          );
          return { ...ticket, seatDefinitionIds };
        });
        setShows((prev) => prev.map((s) => (s.showId === selectedShowId ? savedShow : s)));
        setShowTickets(savedShow.ticketTypes);
        if (showPreview) setEditorMode('preview');
        setDirty(false);
        setShowDirty(false);
        setConflictMessage(null);
        toast.success('Đã lưu cấu hình suất diễn thành công.');

        const committedShowId = selectedShowId;
        const committedShowConfigRevision = res.configRevision;
        const commitGen = Date.now();

        // Remove from memory draft cache for the newly committed show
        perShowDraftsRef.current.delete(committedShowId);

        // In serverDraftRef: remove the committed show's old draft
        if (serverDraftRef.current?.shows) {
          delete serverDraftRef.current.shows[committedShowId];
        }

        // If there was a previous cleanup target, only delete it if it is truly stale
        if (draftCleanupTarget && serverDraftRef.current?.shows) {
          const targetShowId = draftCleanupTarget.showId;
          const targetDraft = serverDraftRef.current.shows[targetShowId];
          const hasNewLocalDraft = perShowDraftsRef.current.has(targetShowId);
          if (
            !hasNewLocalDraft &&
            targetDraft &&
            (targetDraft.showConfigRevision == null ||
              targetDraft.showConfigRevision < draftCleanupTarget.cleanBeforeConfigRevision ||
              (targetDraft.draftGeneration != null &&
                targetDraft.draftGeneration <= draftCleanupTarget.committedGeneration))
          ) {
            delete serverDraftRef.current.shows[targetShowId];
          }
        }

        try {
          const remainingShowsRecord: Record<string, ServerShowDraft> = {};
          if (serverDraftRef.current?.shows) {
            Object.assign(remainingShowsRecord, serverDraftRef.current.shows);
          }
          delete remainingShowsRecord[committedShowId];

          if (draftCleanupTarget) {
            const targetShowId = draftCleanupTarget.showId;
            const targetDraft = remainingShowsRecord[targetShowId];
            const hasNewLocalDraft = perShowDraftsRef.current.has(targetShowId);
            if (
              !hasNewLocalDraft &&
              targetDraft &&
              (targetDraft.showConfigRevision == null ||
                targetDraft.showConfigRevision < draftCleanupTarget.cleanBeforeConfigRevision ||
                (targetDraft.draftGeneration != null &&
                  targetDraft.draftGeneration <= draftCleanupTarget.committedGeneration))
            ) {
              delete remainingShowsRecord[targetShowId];
            }
          }

          for (const [sId, cached] of perShowDraftsRef.current.entries()) {
            if (sId !== committedShowId) {
              const sObj = shows.find((s) => s.showId === sId);
              remainingShowsRecord[sId] = {
                showConfigRevision: sObj?.configRevision ?? cached.showConfigRevision ?? 1,
                draftGeneration: cached.draftGeneration ?? commitGen,
                zones: cached.zones,
                bgImageUrl: cached.bgImageUrl,
                bgRotation: cached.bgRotation,
                ticketAssignments: (cached.tickets ?? []).map((t) => ({
                  ticketTypeId: t.id,
                  salesMode: t.salesMode ?? TicketSalesMode.Unconfigured,
                  sectionId: t.seatMapSectionId ?? null,
                  overrideCapacity: isGaMode(t.salesMode) ? t.capacity : null,
                })),
              };
            }
          }
          const updatedDraftObj = {
            selectedShowId: selectedShowId ?? null,
            shows: remainingShowsRecord,
          };
          const draftRes = await catalogApi.saveEventDraft(eventId, {
            expectedRevision: serverDraftRevision,
            schemaVersion: 1,
            draftJson: JSON.stringify(updatedDraftObj),
          });
          serverDraftRef.current = updatedDraftObj;
          setServerDraftRevision(draftRes.revision);
          setDraftCleanupError(null);
          setDraftCleanupTarget(null);
        } catch (cleanErr: unknown) {
          console.warn('Could not clean up draft for show:', cleanErr);
          const errDetail =
            cleanErr instanceof ApiError && cleanErr.status === 409
              ? 'Bản nháp máy chủ bị xung đột (409).'
              : cleanErr instanceof Error
                ? cleanErr.message
                : 'Lỗi kết nối khi dọn bản nháp.';
          setDraftCleanupTarget({
            showId: committedShowId,
            cleanBeforeConfigRevision: committedShowConfigRevision,
            committedGeneration: commitGen,
          });
          setDraftCleanupError(errDetail);
          toast.error(
            `Đã lưu cấu hình suất diễn thành công, nhưng chưa đồng bộ xóa được bản nháp trên máy chủ: ${errDetail}`
          );
        }
      } catch (err: unknown) {
        if (err instanceof ApiError && err.status === 409) {
          setConflictMessage(
            'Cấu hình suất diễn đã bị thay đổi trên máy chủ. Bản chỉnh sửa hiện tại được giữ nguyên; hãy tải lại dữ liệu trước khi lưu.'
          );
        } else {
          toast.error(err instanceof Error ? err.message : 'Không thể lưu cấu hình suất diễn.');
        }
      } finally {
        setSaving(false);
      }
    },
    [
      eventId,
      selectedShowId,
      venueId,
      shows,
      showTickets,
      zones,
      bgImageUrl,
      bgRotation,
      serverDraftRevision,
      draftCleanupTarget,
      confirm,
      toast,
    ]
  );

  const handleRetryDraftCleanup = useCallback(async () => {
    if (!eventId || !draftCleanupTarget) return;
    try {
      const remainingShowsRecord: Record<string, ServerShowDraft> = {};
      if (serverDraftRef.current?.shows) {
        Object.assign(remainingShowsRecord, serverDraftRef.current.shows);
      }

      const targetShowId = draftCleanupTarget.showId;
      const targetServerDraft = remainingShowsRecord[targetShowId];

      // Only purge targetShowId if its server draft is stale (< cleanBeforeConfigRevision or generation <= committedGeneration)
      // AND it doesn't have an active or cached post-commit draft!
      const cachedTargetDraft = perShowDraftsRef.current.get(targetShowId);
      const isTargetDraftStale = Boolean(
        cachedTargetDraft &&
        ((cachedTargetDraft.showConfigRevision != null &&
          cachedTargetDraft.showConfigRevision < draftCleanupTarget.cleanBeforeConfigRevision) ||
          (cachedTargetDraft.draftGeneration != null &&
            cachedTargetDraft.draftGeneration <= draftCleanupTarget.committedGeneration))
      );
      const hasNewLocalDraft = perShowDraftsRef.current.has(targetShowId) && !isTargetDraftStale;
      const isTargetCurrentlySelectedAndDirty =
        selectedShowId === targetShowId && (dirty || showDirty);

      if (
        !hasNewLocalDraft &&
        !isTargetCurrentlySelectedAndDirty &&
        targetServerDraft &&
        (targetServerDraft.showConfigRevision == null ||
          targetServerDraft.showConfigRevision < draftCleanupTarget.cleanBeforeConfigRevision ||
          (targetServerDraft.draftGeneration != null &&
            targetServerDraft.draftGeneration <= draftCleanupTarget.committedGeneration))
      ) {
        delete remainingShowsRecord[targetShowId];
      }

      // Preserve shows in memory cache. Skip stale pre-commit drafts for targetShowId!
      for (const [sId, cached] of perShowDraftsRef.current.entries()) {
        if (
          sId === targetShowId &&
          ((cached.showConfigRevision != null &&
            cached.showConfigRevision < draftCleanupTarget.cleanBeforeConfigRevision) ||
            (cached.draftGeneration != null &&
              cached.draftGeneration <= draftCleanupTarget.committedGeneration))
        ) {
          continue;
        }
        const sObj = shows.find((s) => s.showId === sId);
        remainingShowsRecord[sId] = {
          showConfigRevision: sObj?.configRevision ?? cached.showConfigRevision ?? 1,
          draftGeneration: cached.draftGeneration ?? Date.now(),
          zones: cached.zones,
          bgImageUrl: cached.bgImageUrl,
          bgRotation: cached.bgRotation,
          ticketAssignments: (cached.tickets ?? []).map((t) => ({
            ticketTypeId: t.id,
            salesMode: t.salesMode ?? TicketSalesMode.Unconfigured,
            sectionId: t.seatMapSectionId ?? null,
            overrideCapacity: isGaMode(t.salesMode) ? t.capacity : null,
          })),
        };
      }

      // If user is currently editing any show (including targetShowId) in live state (dirty || showDirty),
      // preserve those live edits in remainingShowsRecord as a post-commit draft!
      if (selectedShowId && (dirty || showDirty)) {
        const sObj = shows.find((s) => s.showId === selectedShowId);
        remainingShowsRecord[selectedShowId] = {
          showConfigRevision: sObj?.configRevision ?? 1,
          draftGeneration: Date.now(),
          zones,
          bgImageUrl,
          bgRotation,
          ticketAssignments: showTickets.map((t) => ({
            ticketTypeId: t.id,
            salesMode: t.salesMode ?? TicketSalesMode.Unconfigured,
            sectionId: t.seatMapSectionId ?? null,
            overrideCapacity: isGaMode(t.salesMode) ? t.capacity : null,
          })),
        };
      }

      const updatedDraftObj = {
        selectedShowId: selectedShowId ?? null,
        shows: remainingShowsRecord,
      };
      const draftRes = await catalogApi.saveEventDraft(eventId, {
        expectedRevision: serverDraftRevision,
        schemaVersion: 1,
        draftJson: JSON.stringify(updatedDraftObj),
      });
      serverDraftRef.current = updatedDraftObj;
      setServerDraftRevision(draftRes.revision);
      setDraftCleanupError(null);
      setDraftCleanupTarget(null);
      toast.success('Đã dọn dẹp bản nháp trên máy chủ thành công.');
    } catch (err: unknown) {
      toast.error(err instanceof Error ? err.message : 'Không thể dọn bản nháp.');
    }
  }, [
    eventId,
    draftCleanupTarget,
    selectedShowId,
    shows,
    showTickets,
    zones,
    bgImageUrl,
    bgRotation,
    dirty,
    showDirty,
    serverDraftRevision,
    toast,
  ]);

  const handleCreateTicketSubmit = useCallback(
    async (data: { name: string; price: number; capacity: number; salesMode: TicketSalesMode }) => {
      if (!selectedShowId) return;
      const newTicket = await catalogApi.createTicketType(selectedShowId, {
        name: data.name,
        price: data.price,
        capacity: data.capacity,
        saleStartAt: new Date().toISOString(),
        saleEndAt: new Date(Date.now() + 30 * 24 * 3600 * 1000).toISOString(),
        salesMode: data.salesMode,
        plannedCapacity: data.capacity,
      });
      const ticketWithMode: TicketTypeDto = {
        ...newTicket,
        salesMode: data.salesMode,
        plannedCapacity: data.capacity,
      };
      setShowTickets((prev) => [...prev, ticketWithMode]);
      // Create and update each advance the show revision once. Delete leaves it unchanged.
      setShows((prev) =>
        prev.map((s) =>
          s.showId === selectedShowId
            ? {
                ...s,
                configRevision: s.configRevision + 1,
                ticketTypes: [...s.ticketTypes, ticketWithMode],
              }
            : s
        )
      );
      pendingCommitRef.current = null;
      setShowDirty(true);
      toast.success('Đã tạo loại vé thành công.');
    },
    [selectedShowId, toast]
  );

  const handleUpdateTicketSubmit = useCallback(
    async (data: { name: string; price: number; capacity: number }) => {
      if (!editTicketModalTarget || !selectedShowId) return;
      const updated = await catalogApi.updateTicketType(editTicketModalTarget.id, {
        name: data.name,
        price: data.price,
        capacity: data.capacity,
        seatMapSectionSpecified: false,
        expectedRevision: editTicketModalTarget.revision ?? 1,
      });
      setShowTickets((prev) =>
        prev.map((t) =>
          t.id === updated.id
            ? {
                ...t,
                name: updated.name,
                price: updated.price,
                capacity: updated.capacity,
                revision: updated.revision,
                // Preserve local uncommitted assignment:
                salesMode: t.salesMode,
                seatMapSectionId: t.seatMapSectionId,
                plannedCapacity: t.plannedCapacity,
              }
            : t
        )
      );
      setShows((prev) =>
        prev.map((s) =>
          s.showId === selectedShowId
            ? {
                ...s,
                configRevision: s.configRevision + 1,
                ticketTypes: s.ticketTypes.map((t) =>
                  t.id === updated.id
                    ? {
                        ...t,
                        name: updated.name,
                        price: updated.price,
                        capacity: updated.capacity,
                        revision: updated.revision,
                      }
                    : t
                ),
              }
            : s
        )
      );
      pendingCommitRef.current = null;
      setShowDirty(true);
      toast.success('Đã cập nhật loại vé.');
    },
    [editTicketModalTarget, selectedShowId, toast]
  );

  const handleDeleteTicketAction = useCallback(
    async (ticketId: string) => {
      if (!selectedShowId) return;
      setSaving(true);
      try {
        await catalogApi.deleteTicketType(ticketId);
      } catch (error) {
        toast.error(error instanceof Error ? error.message : 'Không thể xóa loại vé.');
        return;
      } finally {
        setSaving(false);
      }
      setShowTickets((prev) => prev.filter((t) => t.id !== ticketId));
      setShows((prev) =>
        prev.map((s) =>
          s.showId === selectedShowId
            ? { ...s, ticketTypes: s.ticketTypes.filter((t) => t.id !== ticketId) }
            : s
        )
      );
      pendingCommitRef.current = null;
      setShowDirty(true);
      toast.success('Đã xóa loại vé.');
    },
    [selectedShowId, toast]
  );

  const handleToggleSalesModeAction = useCallback(
    (ticketId: string, currentMode?: TicketSalesMode) => {
      const nextMode: TicketSalesMode = isGaMode(currentMode)
        ? TicketSalesMode.Unconfigured
        : TicketSalesMode.GeneralAdmission;
      setShowTickets((prev) =>
        prev.map((t) => {
          if (t.id !== ticketId) return t;
          return {
            ...t,
            salesMode: nextMode,
            seatMapSectionId: isGaMode(nextMode) ? undefined : t.seatMapSectionId,
          };
        })
      );
      pendingCommitRef.current = null;
      setShowDirty(true);
      setDirty(true);
    },
    []
  );

  const handleAssignTicketToZoneAction = useCallback(
    (ticketId: string, zoneKey: string) => {
      const zone = zones.find((z) => z.id === zoneKey || z.clientId === zoneKey);
      if (!zone) return;

      setShowTickets((prev) =>
        prev.map((t) => {
          if (isMappedMode(t.salesMode) && t.seatMapSectionId === zoneKey && t.id !== ticketId) {
            return { ...t, salesMode: TicketSalesMode.Unconfigured, seatMapSectionId: undefined };
          }
          if (t.id === ticketId) {
            const newCap =
              zone.type === 1
                ? zoneSeatCapacity(zone)
                : (shows
                    .find((show) => show.showId === selectedShowId)
                    ?.ticketTypes.find((item) => item.id === ticketId)?.capacity ?? t.capacity);
            return {
              ...t,
              salesMode: TicketSalesMode.Mapped,
              seatMapSectionId: zoneKey,
              capacity: newCap,
            };
          }
          return t;
        })
      );
      pendingCommitRef.current = null;
      setShowDirty(true);
      setDirty(true);
      toast.success(`Đã gắn vé vào khu "${zone.name}".`);
    },
    [zones, toast, shows, selectedShowId]
  );

  const handleUnassignTicketAction = useCallback(
    (ticketId: string) => {
      setShowTickets((prev) =>
        prev.map((t) => {
          if (t.id !== ticketId) return t;
          return { ...t, salesMode: TicketSalesMode.Unconfigured, seatMapSectionId: undefined };
        })
      );
      pendingCommitRef.current = null;
      setShowDirty(true);
      setDirty(true);
      toast.success('Đã bỏ liên kết khu vực.');
    },
    [toast]
  );

  const handleCreateShowSubmit = useCallback(
    async (startAt: string, endAt: string) => {
      if (!eventId) return;
      const newShowDto = await catalogApi.createShow(eventId, { startAt, endAt });
      const newShowEditor: ShowEditorDto = {
        showId: newShowDto.id,
        startAt: newShowDto.startAt,
        endAt: newShowDto.endAt,
        status: newShowDto.status,
        mapVersionId: null,
        configRevision: 1,
        ticketTypes: [],
      };
      setShows((prev) => [...prev, newShowEditor]);
      void applyShow(newShowEditor.showId, false, newShowEditor);
      toast.success('Đã tạo suất diễn mới.');
    },
    [eventId, applyShow, toast]
  );

  const handleUpdateShowScheduleSubmit = useCallback(
    async (startAt: string, endAt: string) => {
      if (!selectedShowId) return;
      const updated = await catalogApi.updateShowSchedule(selectedShowId, { startAt, endAt });
      setShows((prev) =>
        prev.map((s) =>
          s.showId === selectedShowId ? { ...s, startAt: updated.startAt, endAt: updated.endAt } : s
        )
      );
      toast.success('Đã cập nhật thời gian suất diễn.');
    },
    [selectedShowId, toast]
  );

  const handleDeleteShowAction = useCallback(async () => {
    if (!selectedShowId) return;
    await catalogApi.deleteShow(selectedShowId);
    const remaining = shows.filter((s) => s.showId !== selectedShowId);
    setShows(remaining);
    if (remaining.length > 0) {
      void applyShow(remaining[0].showId);
    } else {
      setSelectedShowId(null);
      setShowTickets([]);
      setZones([]);
    }
    toast.success('Đã xóa suất diễn.');
  }, [selectedShowId, shows, applyShow, toast]);

  const showHasDraft = Boolean(
    (selectedShowId && perShowDraftsRef.current.has(selectedShowId)) ||
    (selectedShowId && serverDraftRef.current?.shows?.[selectedShowId]) ||
    dirty ||
    showDirty
  );

  useEffect(() => {
    if (editorMode === 'preview' && selectedShowId && hasShowEditor) {
      if (showHasDraft) {
        // Draft preview: compute local preview DTO from live editor state
        const currentShow = shows.find((s) => s.showId === selectedShowId);
        const activeTickets = showTickets.filter((t) => t.status !== 3);
        const issues: string[] = [];

        if (activeTickets.length === 0) {
          issues.push('Suất diễn chưa có loại vé hoạt động nào.');
        }

        const seenSec = new Set<string>();

        for (const t of activeTickets) {
          if (isUnconfiguredMode(t.salesMode)) {
            issues.push(`Hạng vé "${t.name}" chưa được cấu hình chế độ bán.`);
          } else if (isMappedMode(t.salesMode)) {
            if (!t.seatMapSectionId) {
              issues.push(
                `Hạng vé "${t.name}" ở chế độ Chọn ghế nhưng chưa được gán vào khu vực nào.`
              );
            } else {
              const assignedZone = zones.find(
                (z) => z.id === t.seatMapSectionId || z.clientId === t.seatMapSectionId
              );
              if (!assignedZone) {
                issues.push(`Khu vực sơ đồ của hạng vé "${t.name}" không tồn tại trong bản đồ.`);
              } else if (assignedZone.type === 1) {
                const activeSeatCount = zoneSeatCapacity(assignedZone);
                if (activeSeatCount === 0) {
                  issues.push(
                    `Khu vực ghế ngồi "${assignedZone.name}" của hạng vé "${t.name}" không có ghế nào đang hoạt động.`
                  );
                }
              }
            }
          } else if (isGaMode(t.salesMode)) {
            if (t.capacity <= 0) {
              issues.push(`Số lượng vé cho hạng vé "${t.name}" phải lớn hơn 0.`);
            }
            if (t.seatMapSectionId) {
              const assignedZone = zones.find(
                (z) => z.id === t.seatMapSectionId || z.clientId === t.seatMapSectionId
              );
              if (!assignedZone) {
                issues.push(`Khu vực sơ đồ của hạng vé "${t.name}" không tồn tại trong bản đồ.`);
              }
            }
          }

          if (t.seatMapSectionId) {
            const assignedZone = zones.find(
              (z) => z.id === t.seatMapSectionId || z.clientId === t.seatMapSectionId
            );
            const secKey = (
              assignedZone ? assignedZone.id || assignedZone.clientId : t.seatMapSectionId
            ).toLowerCase();
            if (seenSec.has(secKey)) {
              const dupMsg = 'Có nhiều hơn một hạng vé cùng gắn vào một khu vực.';
              if (!issues.includes(dupMsg)) {
                issues.push(dupMsg);
              }
            } else {
              seenSec.add(secKey);
            }
          }
        }
        setPreviewData({
          showId: selectedShowId,
          startAt: currentShow?.startAt ?? '',
          endAt: currentShow?.endAt ?? '',
          status: currentShow?.status ?? 0,
          mapVersionId: currentShow?.mapVersionId,
          configRevision: currentShow?.configRevision ?? 1,
          map: venueId ? editorZonesToVenueMap(venueId, bgImageUrl, bgRotation, zones) : null,
          tickets: showTickets.map((t) => {
            const z = zones.find(
              (item) => item.id === t.seatMapSectionId || item.clientId === t.seatMapSectionId
            );
            return {
              id: t.id,
              name: t.name,
              price: t.price,
              currency: t.currency ?? 'VND',
              capacity:
                z?.type === 1 && isMappedMode(t.salesMode) ? zoneSeatCapacity(z) : t.capacity,
              plannedCapacity: t.plannedCapacity,
              salesMode: (t.salesMode ?? TicketSalesMode.Unconfigured) as TicketSalesMode,
              seatMapSectionId: t.seatMapSectionId ?? null,
              sectionName: z?.name ?? null,
              status: t.status,
            };
          }),
          isReadyForSale: activeTickets.length > 0 && issues.length === 0,
          validationIssues: issues,
        });
        setPreviewLoading(false);
      } else {
        // Committed preview: fetch authoritative preview from server
        let cancelled = false;
        setPreviewLoading(true);
        catalogApi
          .getShowPreview(selectedShowId)
          .then((data) => {
            if (!cancelled) setPreviewData(data);
          })
          .catch(() => {
            if (!cancelled) {
              setPreviewData(null);
            }
          })
          .finally(() => {
            if (!cancelled) setPreviewLoading(false);
          });
        return () => {
          cancelled = true;
        };
      }
    }
  }, [
    editorMode,
    selectedShowId,
    hasShowEditor,
    showHasDraft,
    shows,
    showTickets,
    venueId,
    bgImageUrl,
    bgRotation,
    zones,
  ]);

  const saveMap = useCallback(async () => {
    if (!venueId || mapLocked || tokenConflict || pendingFile || saving) return;

    if (isDirectVenueMode) {
      const targetVenueId = venueId;
      // A saved or imported section can contain explicit seats without an outline.
      // Do not accept an incomplete polygon or create an unplaced section.
      const invalid = zones.find(
        (z) =>
          !z.name.trim() || (z.points.length < 6 && (z.points.length > 0 || !editorZoneBounds(z)))
      );
      if (invalid) {
        toast.error('Mỗi khu vực cần có tên và đường bao ít nhất 3 đỉnh hoặc ghế đã đặt vị trí.');
        return;
      }
      const generation = ++saveGenerationRef.current;
      saveAbortControllerRef.current?.abort();
      const controller = new AbortController();
      saveAbortControllerRef.current = controller;
      const signal = controller.signal;
      const isCurrentSave = () =>
        saveGenerationRef.current === generation &&
        saveAbortControllerRef.current === controller &&
        !signal.aborted;

      setSaving(true);
      try {
        const payload: SaveVenueMapRequest = {
          mapImageUrl: bgImageUrl ?? null,
          removeMapImage: !!baselineBgImageUrlRef.current && !bgImageUrl,
          mapImageRotation: bgRotation,
          sections: zones.map(editorZoneToRequest),
        };
        const result = await mapApi.saveVenueMap(targetVenueId, payload, {
          expectedVersion,
          signal,
        });
        signal.throwIfAborted();
        if (!isCurrentSave() || currentVenueIdRef.current !== targetVenueId) return;
        setExpectedVersion(result.version ?? result.expectedVersion);
        const savedZones = result.sections.map(sectionToEditorZone);
        baselineZonesRef.current = savedZones;
        baselineUnknownRef.current = false;
        baselineBgImageUrlRef.current = bgImageUrl;
        baselineBgRotationRef.current = bgRotation;
        indexMapIds(savedZones);
        retiredZonesRef.current.clear();
        setSelectedClientId(null);
        setZones(savedZones);
        setDirty(false);
        setMapDirty(false);
        setTokenConflict(false);
        setConflictMessage(null);
        setDraftStorageWarning(null);
        persistMapDraft(eventId, storageScope, null, venueId);
        toast.success('Đã lưu sơ đồ mẫu địa điểm.');
      } catch (error) {
        if (signal.aborted || !isCurrentSave() || currentVenueIdRef.current !== targetVenueId)
          return;
        if (error instanceof ApiError && (error.status === 409 || error.status === 412)) {
          const code = Number(error.problem?.code);
          if (code === 4003) {
            setMapLocked(true);
            setMapLockReason(
              'Sơ đồ mẫu đã bị khóa (đã được sử dụng bởi sự kiện đã mở bán hoặc hoàn thành).'
            );
          } else {
            setTokenConflict(true);
            setConflictMessage(
              'Sơ đồ mẫu đã bị thay đổi bởi phiên khác hoặc phiên bản trên server mới hơn. Bản chỉnh sửa hiện tại được giữ nguyên; bấm "Cập nhật revision & giữ bản sửa" để tiếp tục.'
            );
          }
        } else {
          toast.error(error instanceof Error ? error.message : 'Không thể lưu sơ đồ.');
        }
      } finally {
        if (isCurrentSave()) {
          setSaving(false);
        }
        if (saveAbortControllerRef.current === controller) {
          saveAbortControllerRef.current = null;
        }
      }
      return;
    }

    const hasSyncableShows = eventShows.some((show) => !closedShowIds.has(show.id));
    const clearVersionOperation = () => {
      versionResourceIdRef.current = undefined;
      setVersionSyncStage(undefined);
    };
    if (!dirty && pendingRelinksRef.current.size === 0 && !versionResourceIdRef.current) {
      toast.info('Không có thay đổi để lưu.');
      return;
    }
    const seatedRelinkNames = [...pendingRelinksRef.current.entries()].flatMap(
      ([ticketId, target]) => {
        const ticket = eventTickets.find((candidate) => candidate.id === ticketId);
        if (!ticket) return [];
        const sectionKey = effectiveSectionOf(ticket);
        if (!sectionKey) return [];
        const isSeatedZone = zones.some(
          (zone) => zone.type === 1 && (zone.id === sectionKey || zone.clientId === sectionKey)
        );
        if (!isSeatedZone) return [];
        if (target.seatDefinitionIdsSpecified && (target.seatDefinitionIds?.length ?? 0) > 0)
          return [];
        return [ticket.name];
      }
    );
    if (seatedRelinkNames.length > 0) {
      toast.error(
        `Hạng vé ghế cố định cần được gán ghế trong Lịch suất diễn: ${seatedRelinkNames.join(', ')}.`
      );
      return;
    }
    if (
      !mapDirty &&
      pendingRelinksRef.current.size > 0 &&
      versionSyncStageRef.current !== 'second-put' &&
      versionSyncStageRef.current !== 'second-sync'
    ) {
      const generation = ++saveGenerationRef.current;
      const controller = new AbortController();
      saveAbortControllerRef.current = controller;
      const signal = controller.signal;
      const isCurrentSave = () =>
        saveGenerationRef.current === generation &&
        saveAbortControllerRef.current === controller &&
        !signal.aborted;
      const normalizeName = (value: string) => value.trim().toLocaleLowerCase('vi-VN');
      const canRetryWithoutMapPut = [...pendingRelinksRef.current.values()].every(
        (target) =>
          target.sectionId !== undefined ||
          (target.sectionName !== undefined &&
            zones.some(
              (zone) => zone.id && normalizeName(zone.name) === normalizeName(target.sectionName!)
            ))
      );
      if (canRetryWithoutMapPut) {
        setSaving(true);
        try {
          if (!mapVersionId) await syncAssignedMapVersion(undefined, signal);
          signal.throwIfAborted();
          const relinkFailures = await runPendingRelinks(zones, undefined, signal);
          signal.throwIfAborted();
          if (relinkFailures.length > 0) {
            if (!isCurrentSave()) return;
            setDirty(true);
            toast.info(`Cần thử lại liên kết hạng vé: ${relinkFailures.join(', ')}`);
          } else {
            if (!isCurrentSave()) return;
            setDirty(false);
            setDraftStorageWarning(null);
            clearVersionOperation();
            persistMapDraft(eventId, storageScope, null, venueId);
            toast.success('Đã thử lại liên kết hạng vé.');
          }
        } catch (error) {
          if (!isCurrentSave()) return;
          setDirty(true);
          toast.error(
            error instanceof Error ? error.message : 'Không thể thử lại liên kết hạng vé.'
          );
        } finally {
          if (isCurrentSave()) setSaving(false);
          if (saveAbortControllerRef.current === controller) saveAbortControllerRef.current = null;
        }
        return;
      }
    }
    const issues = validateEditorZones(zones, {
      knownSectionIds: knownSectionIdsRef.current,
      knownRowIds: knownRowIdsRef.current,
      knownSeatIds: knownSeatIdsRef.current,
      stableSectionNames: stableSectionNamesRef.current,
    });
    if (issues.length > 0) {
      toast.error(`Không thể lưu: ${validationMessage(issues)}`);
      const first = issues[0].path.match(/^zones\[(\d+)]/);
      if (first) setSelectedClientId(zones[Number(first[1])]?.clientId ?? null);
      return;
    }

    const normalizeRelinkName = (value: string) => value.trim().toLocaleLowerCase('vi-VN');
    const unresolvedNameRelinks = [...pendingRelinksRef.current.entries()].filter(
      ([, target]) =>
        target.sectionName !== undefined &&
        !zones.some(
          (zone) => normalizeRelinkName(zone.name) === normalizeRelinkName(target.sectionName!)
        )
    );
    if (unresolvedNameRelinks.length > 0) {
      toast.error(
        'Chưa tìm thấy khu vực đích cho một số liên kết hạng vé; hãy chọn lại trước khi lưu.'
      );
      return;
    }
    if (mixedAssignedVersions) {
      toast.info(
        'Các suất đang dùng nhiều map version; kiểm tra sức chứa sẽ do Catalog thực hiện sau khi đồng bộ.'
      );
    }

    // Optimistic capacity feedback only. Catalog still revalidates venue/show/status
    // and capacity; the browser is not allowed to turn this into authority.
    const capacityIssues: string[] = [];
    if (!mixedAssignedVersions) {
      for (const zone of zones) {
        const zoneKey = zone.id || zone.clientId;
        const zoneCap =
          zone.type === 0 ? Math.max(0, Math.floor(zone.gaCapacity || 0)) : zoneSeatCapacity(zone);
        const linked = eventTickets.filter((t) => effectiveSectionOf(t) === zoneKey);
        const byShow = new Map<string, number>();
        for (const ticket of linked)
          byShow.set(ticket.showId, (byShow.get(ticket.showId) ?? 0) + ticket.capacity);
        for (const ticketsCap of byShow.values()) {
          if ((zone.type !== 0 || zoneCap > 0) && ticketsCap > zoneCap) {
            capacityIssues.push(
              `"${zone.name}": một suất cần ${ticketsCap.toLocaleString('vi-VN')} chỗ nhưng khu vực chỉ có ${zoneCap.toLocaleString('vi-VN')}`
            );
          }
        }
      }
    }
    if (capacityIssues.length > 0) {
      toast.error(['Không thể lưu — số vé vượt sức chứa khu vực:', ...capacityIssues].join('\n'));
      return;
    }

    const retiredSectionIds = new Set(retiredZonesRef.current.keys());
    const removedExistingIds = new Set(retiredSectionIds);
    for (const zone of zones) {
      if (zone.id) removedExistingIds.delete(mapIdKey(zone.id));
    }
    const needsTwoPhase =
      versionSyncStageRef.current === 'second-put' ||
      versionSyncStageRef.current === 'second-sync' ||
      (retiredSectionIds.size > 0 &&
        [...pendingRelinksRef.current.entries()].some(
          ([, target]) =>
            target.fromSectionId && retiredSectionIds.has(mapIdKey(target.fromSectionId))
        )) ||
      (removedExistingIds.size > 0 &&
        [...pendingRelinksRef.current.entries()].some(([ticketId, target]) => {
          const ticket = eventTickets.find((candidate) => candidate.id === ticketId);
          const fromSectionId = target.fromSectionId ?? ticket?.seatMapSectionId;
          return (
            !!fromSectionId &&
            removedExistingIds.has(mapIdKey(fromSectionId)) &&
            (target.sectionId !== undefined ||
              target.sectionClientId !== undefined ||
              target.sectionName !== undefined)
          );
        }));
    const unsafeRetiredTickets = eventTickets.filter((ticket) => {
      const target = pendingRelinksRef.current.get(ticket.id);
      const hasResolvableTarget = Boolean(
        target?.sectionId ||
        target?.sectionClientId ||
        (target?.sectionName &&
          zones.some(
            (zone) => normalizeRelinkName(zone.name) === normalizeRelinkName(target.sectionName!)
          ))
      );
      return (
        !!ticket.seatMapSectionId &&
        removedExistingIds.has(mapIdKey(ticket.seatMapSectionId)) &&
        !hasResolvableTarget
      );
    });
    if (unsafeRetiredTickets.length > 0) {
      toast.error(
        `Chưa thể xoá section đang được hạng vé dùng: ${unsafeRetiredTickets.map((ticket) => ticket.name).join(', ')}. Hãy chuyển liên kết trước.`
      );
      return;
    }
    const firstZones = needsTwoPhase
      ? [
          ...zones,
          ...[...retiredZonesRef.current.values()].filter(
            (zone) => zone.id && removedExistingIds.has(mapIdKey(zone.id))
          ),
        ]
      : zones;
    const secondPhaseZones = zones.filter(
      (zone) => !zone.id || !retiredSectionIds.has(mapIdKey(zone.id))
    );

    const normalizeName = (value: string) => value.trim().toLocaleLowerCase('vi-VN');
    const applySavedState = (
      savedZones: EditorZone[],
      saved: SaveVenueMapResult,
      token: string | number | undefined
    ) => {
      setZones(savedZones);
      baselineZonesRef.current = savedZones;
      baselineUnknownRef.current = false;
      baselineBgImageUrlRef.current = bgImageUrl;
      baselineBgRotationRef.current = bgRotation;
      setSelectedClientId(null);
      setExpectedVersion(saved.expectedVersion ?? saved.version ?? saved.etag ?? token);
      indexMapIds(savedZones);
    };
    const committedMapState: {
      current: { zones: EditorZone[]; token: string | number | undefined } | null;
    } = { current: null };
    const saveOne = async (
      submittedZones: EditorZone[],
      token: string | number | undefined,
      signal: AbortSignal
    ) => {
      const payload: SaveVenueMapRequest = {
        mapImageUrl: bgImageUrl ?? null,
        removeMapImage: !bgImageUrl,
        mapImageRotation: bgRotation,
        sections: submittedZones.map(editorZoneToRequest),
      };
      let saved: SaveVenueMapResult;
      try {
        saved = await mapApi.saveVenueMap(venueId, payload, { expectedVersion: token, signal });
      } catch (error) {
        if (
          !(error instanceof ApiError) ||
          error.status !== 409 ||
          signal.aborted ||
          Number(error.problem?.code) === 4004
        )
          throw error;
        const reconciled = await mapApi.getVenueMap(venueId, signal);
        if (!mapContentMatches(venueId, reconciled, payload, submittedZones)) throw error;
        saved = {
          venueId,
          expectedVersion: reconciled?.expectedVersion ?? reconciled?.version ?? reconciled?.etag,
          version: reconciled?.version,
          etag: reconciled?.etag,
          sections: reconciled!.sections,
        };
      }
      signal.throwIfAborted();
      if (
        !saved ||
        typeof saved.venueId !== 'string' ||
        !Array.isArray(saved.sections) ||
        saved.sections.length !== submittedZones.length ||
        saved.sections.some(
          (section) =>
            !section || typeof section.id !== 'string' || typeof section.name !== 'string'
        )
      ) {
        throw new Error(
          'Phản hồi lưu không đúng venue hoặc thiếu section; bản nháp chưa được thay thế.'
        );
      }
      if (saved.venueId.toLowerCase() !== venueId.toLowerCase()) {
        throw new Error('Phản hồi lưu không khớp venue; bản nháp chưa được thay thế.');
      }
      if (
        !submittedZones.every((zone) =>
          saved.sections.some(
            (section) =>
              Boolean(zone.id && section.id === zone.id) ||
              normalizeName(zone.name) === normalizeName(section.name)
          )
        )
      ) {
        throw new Error(
          'Phản hồi lưu không đầy đủ section; bản nháp chưa được thay thế, hãy thử lại.'
        );
      }
      const savedZones = saved.sections.map((section) => {
        const converted = sectionToEditorZone(section);
        const submitted = submittedZones.find(
          (zone) =>
            (zone.id && zone.id === section.id) ||
            normalizeName(zone.name) === normalizeName(section.name)
        );
        return submitted ? { ...converted, clientId: submitted.clientId } : converted;
      });
      // The server assigns new IDs during this PUT. Validate the returned layout
      // before indexing its generated and detailed seats for subsequent edits.
      const responseIssues = validateEditorZones(savedZones);
      if (responseIssues.length > 0)
        throw new Error(`Phản hồi lưu không hợp lệ: ${validationMessage(responseIssues)}`);
      const committedToken = saved.expectedVersion ?? saved.version ?? saved.etag ?? token;
      // The response is validated, so the PUT is committed before any later
      // local-state, version-sync, or relink step can fail.
      signal.throwIfAborted();
      committedMapState.current = { zones: savedZones, token: committedToken };
      applySavedState(savedZones, saved, token);
      return { saved, savedZones, token: committedToken };
    };
    const completeOnePhaseSave = () => {
      setMapDirty(false);
      setDirty(false);
      setConflictMessage(null);
      setDraftStorageWarning(null);
      retiredZonesRef.current.clear();
      clearVersionOperation();
      persistMapDraft(eventId, storageScope, null, venueId);
      toast.success('Đã lưu sơ đồ chỗ ngồi!');
    };
    const completeTwoPhaseSave = () => {
      retiredZonesRef.current.clear();
      setMapDirty(false);
      setDirty(false);
      setConflictMessage(null);
      setDraftStorageWarning(null);
      clearVersionOperation();
      persistMapDraft(eventId, storageScope, null, venueId);
      toast.success('Đã lưu sơ đồ và hoàn tất chuyển liên kết hạng vé!');
    };
    const finishSecondPhase = async (
      token: string | number | undefined,
      allocateResourceId: boolean
    ) => {
      signal.throwIfAborted();
      if (allocateResourceId) versionResourceIdRef.current = newMapVersionResourceId();
      setVersionSyncStage('second-put');
      setVersionSyncPending(true);
      const second = await saveOne(secondPhaseZones, token, signal);
      signal.throwIfAborted();
      setVersionSyncStage('second-sync');
      setVersionSyncPending(true);
      await syncAssignedMapVersion(second.token, signal);
      signal.throwIfAborted();
      completeTwoPhaseSave();
    };

    const generation = ++saveGenerationRef.current;
    saveAbortControllerRef.current?.abort();
    const controller = new AbortController();
    saveAbortControllerRef.current = controller;
    const signal = controller.signal;
    const isCurrentSave = () =>
      saveGenerationRef.current === generation &&
      saveAbortControllerRef.current === controller &&
      !signal.aborted;
    if (hasSyncableShows && !versionResourceIdRef.current) {
      versionResourceIdRef.current = newMapVersionResourceId();
      setVersionSyncStage('first-put');
    }
    setVersionSyncPending(hasSyncableShows);
    setSaving(true);
    try {
      if (versionSyncStageRef.current === 'second-sync') {
        await syncAssignedMapVersion(expectedVersion, signal);
        signal.throwIfAborted();
        completeTwoPhaseSave();
        return;
      }
      if (versionSyncStageRef.current === 'first') {
        await syncAssignedMapVersion(expectedVersion, signal);
        signal.throwIfAborted();
        const relinkFailures =
          pendingRelinksRef.current.size > 0
            ? await runPendingRelinks(zones, undefined, signal)
            : [];
        if (relinkFailures.length > 0) {
          setDirty(true);
          setMapDirty(true);
          pendingCommitRef.current = null;
          setVersionSyncPending(true);
          toast.info(
            `Đã lưu sơ đồ nhưng cần thử lại liên kết hạng vé: ${relinkFailures.join(', ')}`
          );
          return;
        }
        if (!needsTwoPhase) {
          completeOnePhaseSave();
          return;
        }
        await finishSecondPhase(expectedVersion, true);
        return;
      }
      if (versionSyncStageRef.current === 'second-put') {
        const awaitingRelinks = pendingRelinksRef.current.size > 0;
        if (awaitingRelinks) {
          await syncAssignedMapVersion(expectedVersion, signal);
          signal.throwIfAborted();
          const relinkFailures = await runPendingRelinks(zones, undefined, signal);
          if (relinkFailures.length > 0) {
            setDirty(true);
            setMapDirty(true);
            pendingCommitRef.current = null;
            setVersionSyncPending(true);
            toast.info(
              `Đã giữ section cũ để an toàn; cần thử lại liên kết hạng vé: ${relinkFailures.join(', ')}`
            );
            return;
          }
        }
        await finishSecondPhase(expectedVersion, awaitingRelinks);
        return;
      }

      const first = await saveOne(firstZones, expectedVersion, signal);
      signal.throwIfAborted();
      setVersionSyncStage(needsTwoPhase ? 'second-put' : 'first');
      await syncAssignedMapVersion(first.token, signal);
      signal.throwIfAborted();
      if (!needsTwoPhase) {
        setMapDirty(false);
        retiredZonesRef.current.clear();
      }
      const relinkFailures = await runPendingRelinks(firstZones, first.saved.sections, signal);
      if (needsTwoPhase) {
        if (relinkFailures.length > 0) {
          setZones(first.savedZones);
          setMapDirty(true);
          pendingCommitRef.current = null;
          setDirty(true);
          setVersionSyncPending(true);
          toast.info(
            `Đã giữ section cũ để an toàn; cần thử lại liên kết hạng vé: ${relinkFailures.join(', ')}`
          );
          return;
        }
        // Relinks now point at sections that exist in the first snapshot. The
        // second replace-all removes the retired section and creates the final
        // immutable successor snapshot. It gets a new per-snapshot resource ID;
        // the first ID remains recoverable until this handoff is persisted.
        await finishSecondPhase(first.token, true);
        return;
      }

      if (relinkFailures.length > 0) {
        setDirty(true);
        setVersionSyncPending(true);
        toast.info(`Đã lưu sơ đồ nhưng cần thử lại liên kết hạng vé: ${relinkFailures.join(', ')}`);
      } else {
        completeOnePhaseSave();
      }
    } catch (err) {
      if (!isCurrentSave()) return;
      if (committedMapState.current) {
        setZones(committedMapState.current.zones);
        setExpectedVersion(committedMapState.current.token);
        setMapDirty(true);
        pendingCommitRef.current = null;
        setDirty(true);
        setVersionSyncPending(true);
      } else {
        setZones(zones);
        setMapDirty(true);
        pendingCommitRef.current = null;
        setDirty(true);
      }
      if (err instanceof ApiError && err.status === 409) {
        const message =
          [err.message, err.problem?.message, err.problem?.detail, err.problem?.title]
            .filter((part): part is string => !!part)
            .join(' · ') || 'Sơ đồ đã thay đổi trên server.';
        const code = Number(err.problem?.code);
        if (code === 4003) {
          setMapLocked(true);
          setMapLockReason(message);
        }
        if (code === 4004) {
          setTokenConflict(true);
          setConflictMessage(
            `${message} Bản nháp cục bộ vẫn được giữ, nhưng không thể gửi lại với revision cũ; hãy tải bản mới hoặc bỏ bản nháp.`
          );
        } else {
          setConflictMessage(message);
        }
        toast.error(message);
      } else {
        toast.error(err instanceof Error ? err.message : 'Lưu sơ đồ thất bại!');
      }
    } finally {
      if (isCurrentSave()) setSaving(false);
      if (saveAbortControllerRef.current === controller) saveAbortControllerRef.current = null;
    }
  }, [
    eventId,
    storageScope,
    venueId,
    isDirectVenueMode,
    indexMapIds,
    mapLocked,
    tokenConflict,
    pendingFile,
    saving,
    dirty,
    mapDirty,
    mapVersionId,
    zones,
    expectedVersion,
    bgImageUrl,
    bgRotation,
    eventTickets,
    eventShows,
    effectiveSectionOf,
    runPendingRelinks,
    syncAssignedMapVersion,
    mixedAssignedVersions,
    closedShowIds,
    setVersionSyncStage,
    toast,
  ]);

  const exportJson = useCallback(() => {
    if (!venueId) {
      toast.error('Không có venue để xuất map JSON.');
      return;
    }
    const issues = validateEditorZones(zones, {
      knownSectionIds: knownSectionIdsRef.current,
      knownRowIds: knownRowIdsRef.current,
      knownSeatIds: knownSeatIdsRef.current,
      stableSectionNames: stableSectionNamesRef.current,
    });
    if (issues.length > 0) {
      toast.error(`Không thể xuất: ${validationMessage(issues)}`);
      return;
    }
    const json = JSON.stringify(
      buildExportPayload(bgImageUrl, bgRotation, zones, venueId, undefined, expectedVersion),
      null,
      2
    );
    if (new Blob([json]).size > MAP_LIMITS.importBytes) {
      toast.error(
        `File xuất quá lớn (tối đa ${Math.floor(MAP_LIMITS.importBytes / 1024 / 1024)} MB).`
      );
      return;
    }
    try {
      // Prove the exact exported bytes can be read back before offering a download.
      parseMapImport(json, {
        venueId,
        knownSectionIds: knownSectionIdsRef.current,
        knownRowIds: knownRowIdsRef.current,
        knownSeatIds: knownSeatIdsRef.current,
        currentZones: zones,
        currentVersion: expectedVersion,
      });
    } catch (err) {
      toast.error(err instanceof MapImportError ? err.message : 'Bản xuất không hợp lệ.');
      return;
    }
    const blob = new Blob([json], { type: 'application/json' });
    const url = URL.createObjectURL(blob);
    const a = document.createElement('a');
    a.href = url;
    a.download = `map_${venueId}_${Date.now()}.json`;
    a.click();
    URL.revokeObjectURL(url);
    toast.success('Đã xuất file JSON');
  }, [bgImageUrl, bgRotation, zones, venueId, expectedVersion, toast]);

  const importJson = useCallback(
    async (file: File) => {
      if (mapLocked || saving) {
        toast.error(mapLockReason ?? 'Sơ đồ đang bất biến hoặc đang lưu, không thể nhập.');
        return;
      }
      const request = ++fileRequest.current;
      setPendingFile('json');
      try {
        if (file.size > MAP_LIMITS.importBytes) {
          throw new MapImportError(
            `File quá lớn (tối đa ${Math.floor(MAP_LIMITS.importBytes / 1024 / 1024)} MB).`
          );
        }
        const text = await file.text();
        if (request !== fileRequest.current) return;
        const parsed = parseMapImport(text, {
          venueId: venueId ?? undefined,
          knownSectionIds: knownSectionIdsRef.current,
          knownRowIds: knownRowIdsRef.current,
          knownSeatIds: knownSeatIdsRef.current,
          currentZones: zones,
          currentVersion: expectedVersion,
        });
        const importedIds = new Set(
          parsed.zones
            .flatMap((zone) => [zone.id && mapIdKey(zone.id), zone.name.trim().toLowerCase()])
            .filter((value): value is string => !!value)
        );
        const retirementCandidates = new Map<string, EditorZone>();
        for (const zone of [...retiredZonesRef.current.values(), ...zones]) {
          if (zone.id) retirementCandidates.set(mapIdKey(zone.id), zone);
        }
        const preservedRetired = [...retirementCandidates.values()].filter(
          (zone) =>
            !importedIds.has(mapIdKey(zone.id ?? '')) &&
            !importedIds.has(zone.name.trim().toLowerCase())
        );
        const importedZones = [...parsed.zones, ...preservedRetired];
        if (isDirectVenueMode) {
          updateRetiredZones(retiredZonesRef.current, [], importedZones);
        }
        hasInitialFitRef.current = false;
        setZones(importedZones);
        if (preservedRetired.length > 0) {
          toast.info(`Đã giữ ${preservedRetired.length} khu vực đã nghỉ trong map khi nhập.`);
        }
        if (bgImageUrl !== parsed.mapImageUrl) {
          setBgImageObj(null);
          setBackgroundError(null);
        }
        setBgImageUrl(parsed.mapImageUrl);
        setBgRotation(parsed.mapImageRotation);
        setSelectedClientId(null);
        markDirty();
        toast.success('Đã nhập dữ liệu từ file JSON; hãy kiểm tra và bấm Lưu.');
      } catch (err) {
        if (request !== fileRequest.current) return;
        const message = err instanceof MapImportError ? err.message : 'File JSON không hợp lệ!';
        toast.error(message);
      } finally {
        if (request === fileRequest.current) setPendingFile(null);
      }
    },
    [
      mapLocked,
      mapLockReason,
      saving,
      venueId,
      bgImageUrl,
      zones,
      expectedVersion,
      toast,
      markDirty,
      isDirectVenueMode,
    ]
  );

  // ============================================================
  // Canvas events
  // ============================================================

  const getRelativePointer = (): { x: number; y: number } | null => {
    const stage = stageRef.current;
    if (!stage) return null;
    const transform = stage.getAbsoluteTransform().copy().invert();
    const pos = stage.getPointerPosition();
    return pos ? transform.point(pos) : null;
  };

  const handleStageClick = (e: Konva.KonvaEventObject<MouseEvent>) => {
    if (previewMode || mapLocked || saving) return;
    if (e.evt.button === 2) return;

    if (tool === 'draw') {
      const pos = getRelativePointer();
      if (
        pos &&
        isUnifiedMode &&
        tempPoints.length >= 6 &&
        Math.hypot(tempPoints[0] - pos.x, tempPoints[1] - pos.y) * scale < 12
      )
        finishPolygon();
      else if (pos) setTempPoints((pts) => [...pts, pos.x, pos.y]);
      return;
    }

    if (tool === 'addSeat') {
      const pos = getRelativePointer();
      if (pos) addSeatAtPointer(pos);
      return;
    }

    // Click nền → bỏ chọn zone
    if (e.target === e.target.getStage() || e.target.getAttr('data-role') === 'bg-image') {
      if (tool === 'select') setSelectedClientId(null);
    }
  };

  const handleStageMouseMove = () => {
    if (mapLocked || saving) return;
    if (tool === 'draw' && tempPoints.length >= 2) {
      const pos = getRelativePointer();
      if (pos) setCursorPos(pos);
    }
  };

  const handleWheel = (e: Konva.KonvaEventObject<WheelEvent>) => {
    e.evt.preventDefault();
    const stage = stageRef.current;
    if (!stage) return;
    const pointer = stage.getPointerPosition();
    if (!pointer) return;

    const mousePointTo = {
      x: (pointer.x - stagePos.x) / scale,
      y: (pointer.y - stagePos.y) / scale,
    };
    const direction = e.evt.deltaY > 0 ? -1 : 1;
    const newScale = Math.max(
      ZOOM_MIN,
      Math.min(ZOOM_MAX, direction > 0 ? scale * 1.08 : scale / 1.08)
    );
    setScale(newScale);
    setStagePos({
      x: pointer.x - mousePointTo.x * newScale,
      y: pointer.y - mousePointTo.y * newScale,
    });
  };

  const handleAnchorDragMove = (clientId: string, vertexIndex: number, node: Konva.Node) => {
    if (mapLocked || saving) return;
    pendingCommitRef.current = null;
    setZones((zs) =>
      zs.map((z) => {
        if (z.clientId !== clientId) return z;
        const points = [...z.points];
        points[vertexIndex * 2] = node.x();
        points[vertexIndex * 2 + 1] = node.y();
        return { ...z, points };
      })
    );
  };

  const handleAnchorDragEnd = (clientId: string) => {
    anchorDragRef.current = null;
    if (movingAnchor.current) {
      movingAnchor.current = false;
      const prev = trackedLayout.current;
      if (prev && prev !== currentLayout)
        setHistory((h) => ({ past: [...h.past.slice(-29), prev], future: [] }));
      trackedLayout.current = currentLayout;
    }
    if (mapLocked || saving) return;
    markDirty();
    // Chọn lại zone đang kéo để form cập nhật số đỉnh
    setSelectedClientId(clientId);
  };

  // ============================================================
  // Keyboard shortcuts (theo PoC: S/D/P/Esc/Enter/Delete/Space)
  // ============================================================

  useEffect(() => {
    const isTypingTarget = () => {
      const el = document.activeElement;
      return !!el && ['INPUT', 'TEXTAREA', 'SELECT'].includes(el.tagName);
    };

    const onKeyDown = (e: KeyboardEvent) => {
      if (
        isTypingTarget() ||
        previewMode ||
        saving ||
        pendingFile ||
        (mapLocked && e.code !== 'Escape') ||
        e.ctrlKey ||
        e.metaKey ||
        e.altKey
      )
        return;
      if (
        isUnifiedMode &&
        (editorMode !== 'design' ||
          copyOpen ||
          switching ||
          createShowModalOpen ||
          editShowModalOpen ||
          createTicketModalOpen ||
          editTicketModalTarget ||
          switchConfirmTargetShowId)
      )
        return;
      if (tool === 'draw' && isUnifiedMode && e.code === 'Escape') {
        cancelDrawing();
        setTool('select');
        return;
      }
      if (tool === 'draw' && isUnifiedMode && ['KeyS', 'KeyP'].includes(e.code)) return;
      if (e.code === 'Enter' && document.activeElement?.tagName === 'BUTTON') return;

      if (e.code === 'Space') {
        spacePressedRef.current = true;
        return;
      }
      switch (e.code) {
        case 'KeyS':
          setTool('select');
          break;
        case 'KeyD':
          if (isUnifiedMode && tool !== 'draw') {
            setIsRightCollapsed(false);
            setSelectedClientId(null);
            setExactSeatMode(false);
          }
          setTool('draw');
          break;
        case 'KeyP':
          setTool('pan');
          break;
        case 'Escape':
          if (tempPoints.length > 0) cancelDrawing();
          else if (tool === 'addSeat') setTool('select');
          else {
            setSelectedClientId(null);
            setPreviewMode(false);
          }
          break;
        case 'Enter':
          if (tool === 'draw') {
            e.preventDefault();
            finishPolygon();
          }
          break;
        case 'Delete':
        case 'Backspace':
          if (tool === 'select' && selectedClientId) deleteZone(selectedClientId);
          break;
        default:
          break;
      }
    };

    const onKeyUp = (e: KeyboardEvent) => {
      if (e.code === 'Space') spacePressedRef.current = false;
    };

    window.addEventListener('keydown', onKeyDown);
    window.addEventListener('keyup', onKeyUp);
    return () => {
      window.removeEventListener('keydown', onKeyDown);
      window.removeEventListener('keyup', onKeyUp);
    };
  }, [
    tool,
    tempPoints.length,
    selectedClientId,
    previewMode,
    mapLocked,
    saving,
    cancelDrawing,
    finishPolygon,
    deleteZone,
    isUnifiedMode,
    editorMode,
    copyOpen,
    switching,
    pendingFile,
    createShowModalOpen,
    editShowModalOpen,
    createTicketModalOpen,
    editTicketModalTarget,
    switchConfirmTargetShowId,
  ]);

  useEffect(
    () => () => {
      persistPendingRelinks(eventId, storageScopeRef.current, pendingRelinksRef.current);
    },
    [eventId]
  );

  useEffect(() => {
    const onBeforeUnload = (e: BeforeUnloadEvent) => {
      if (dirty || versionSyncPending || versionResourceIdRef.current) {
        e.preventDefault();
        e.returnValue = '';
      }
    };
    window.addEventListener('beforeunload', onBeforeUnload);
    return () => window.removeEventListener('beforeunload', onBeforeUnload);
  }, [dirty, versionSyncPending]);

  const rebaseFromLive = useCallback(async () => {
    if (!venueId) return;
    const targetVenueId = venueId;
    const generation = ++rebaseGenerationRef.current;
    rebaseAbortControllerRef.current?.abort();
    const controller = new AbortController();
    rebaseAbortControllerRef.current = controller;
    const signal = controller.signal;
    const isCurrentRebase = () =>
      rebaseGenerationRef.current === generation &&
      rebaseAbortControllerRef.current === controller &&
      !signal.aborted;

    try {
      const live = await mapApi.getVenueMap(targetVenueId, signal);
      signal.throwIfAborted();
      if (!isCurrentRebase() || currentVenueIdRef.current !== targetVenueId) return;
      if (!live) throw new Error('Venue chưa có bản live để rebase.');
      const liveZones = live.sections.map(sectionToEditorZone);
      indexMapIds(liveZones);
      trackedLayout.current = null;
      setHistory({ past: [], future: [] });
      retiredZonesRef.current.clear();
      setZones(liveZones);
      baselineZonesRef.current = liveZones;
      baselineUnknownRef.current = false;
      baselineBgImageUrlRef.current = live.mapImageUrl;
      baselineBgRotationRef.current = live.mapImageRotation ?? 0;
      setBgImageUrl(live.mapImageUrl);
      setBgRotation(live.mapImageRotation ?? 0);
      setExpectedVersion(live.expectedVersion ?? live.version ?? live.etag);
      setMapVersionId(undefined);
      versionResourceIdRef.current = undefined;
      versionSyncStageRef.current = undefined;
      setVersionSyncPending(false);
      setTokenConflict(false);
      setConflictMessage(null);
      setDraftStorageWarning(null);
      setSelectedClientId(null);
      setDirty(true);
      setMapDirty(true);
      pendingCommitRef.current = null;
      toast.success('Đã rebase sang bản live; hãy kiểm tra và lưu lại.');
    } catch (error) {
      if (!signal.aborted && isCurrentRebase() && currentVenueIdRef.current === targetVenueId) {
        toast.error(error instanceof Error ? error.message : 'Không thể tải bản live để rebase.');
      }
    } finally {
      if (rebaseAbortControllerRef.current === controller) {
        rebaseAbortControllerRef.current = null;
      }
    }
  }, [venueId, toast, indexMapIds]);

  const discardConflictDraft = useCallback(() => {
    persistMapDraft(eventId, storageScope, null, venueId);
    persistPendingRelinks(eventId, storageScope, new Map(), venueId);
    pendingRelinksRef.current.clear();
    retiredZonesRef.current.clear();
    versionResourceIdRef.current = undefined;
    versionSyncStageRef.current = undefined;
    setConflictMessage(null);
    setTokenConflict(false);
    setDraftStorageWarning(null);
    navigate(0);
  }, [eventId, storageScope, venueId, navigate]);

  // ============================================================
  // Render guards
  // ============================================================

  if (loading) {
    return (
      <div className="flex h-screen items-center justify-center bg-[#111419]">
        <LoadingState label="Đang tải sơ đồ..." />
      </div>
    );
  }

  if (loadError || !venueId) {
    return (
      <OrganizerLayout
        activeItem="events"
        title={<span className="text-sm font-bold text-white">Thiết lập sơ đồ</span>}
        onCreateEvent={() => undefined}
        onNavigateAccount={() => navigate('/admin')}
        onLogout={() => navigate('/')}
      >
        <div className="mx-auto max-w-xl px-6 py-16 text-center">
          <p className="text-lg font-bold text-white">Không thể mở trình soạn sơ đồ</p>
          <p className="mt-2 text-sm text-[#9ca3af]">{loadError}</p>
          <button
            type="button"
            onClick={() => navigate(-1)}
            className="mt-6 inline-flex items-center gap-1.5 rounded-lg bg-[#22c55e] px-4 py-2 text-xs font-bold text-black transition hover:brightness-110"
          >
            <ArrowLeft className="h-4 w-4" /> Quay lại
          </button>
        </div>
      </OrganizerLayout>
    );
  }

  // ============================================================
  // Sub-views
  // ============================================================

  const toolButtons: { key: Tool; icon: typeof MousePointer2; label: string; hotkey: string }[] = [
    { key: 'select', icon: MousePointer2, label: 'Chọn / Sửa', hotkey: 'S' },
    { key: 'draw', icon: PenTool, label: 'Vẽ khu vực', hotkey: 'D' },
    { key: 'pan', icon: Hand, label: 'Di chuyển', hotkey: 'P' },
  ];

  const jsonActions = (
    <>
      <input
        ref={importInputRef}
        type="file"
        accept="application/json"
        className="hidden"
        onChange={(e) => {
          const file = e.target.files?.[0];
          if (file) void importJson(file);
          e.target.value = '';
        }}
      />
      <button
        type="button"
        onClick={() => importInputRef.current?.click()}
        disabled={
          mapLocked ||
          pendingFile !== null ||
          switching ||
          saving ||
          (isDirectVenueMode && (tool === 'draw' || editorMode !== 'design'))
        }
        className="inline-flex items-center gap-1.5 rounded-lg border border-[#1f2937] px-3 py-2 text-xs font-bold text-[#9ca3af] transition hover:border-[#22c55e] hover:text-[#22c55e] disabled:cursor-not-allowed disabled:opacity-40"
      >
        <Download className="h-3.5 w-3.5" /> Nhập JSON
      </button>
      <button
        type="button"
        onClick={exportJson}
        className="inline-flex items-center gap-1.5 rounded-lg border border-[#1f2937] px-3 py-2 text-xs font-bold text-[#9ca3af] transition hover:border-[#22c55e] hover:text-[#22c55e]"
      >
        <Upload className="h-3.5 w-3.5" /> Xuất JSON
      </button>
    </>
  );

  const headerActions = (
    <div className="flex min-w-0 max-w-full flex-nowrap items-center justify-end gap-2 whitespace-nowrap">
      {jsonActions}
      <button
        type="button"
        onClick={() => setPreviewMode((v) => !v)}
        className={`inline-flex items-center gap-1.5 rounded-lg border px-3 py-2 text-xs font-bold transition ${
          previewMode
            ? 'border-[#22c55e] bg-[#22c55e]/10 text-[#22c55e]'
            : 'border-[#1f2937] text-[#9ca3af] hover:border-[#22c55e] hover:text-[#22c55e]'
        }`}
      >
        <Eye className="h-3.5 w-3.5" /> Xem trước
      </button>
      <button
        type="button"
        onClick={() => void saveMap()}
        disabled={saving || mapLocked || tokenConflict || pendingFile !== null}
        className="inline-flex items-center gap-1.5 rounded-lg bg-[#22c55e] px-4 py-2 text-xs font-bold text-black transition hover:brightness-110 disabled:opacity-50"
      >
        {saving ? (
          <>
            <Loader2 className="h-3.5 w-3.5 animate-spin" /> Đang lưu...
          </>
        ) : (
          <>
            <Save className="h-3.5 w-3.5" /> Lưu sơ đồ
          </>
        )}
      </button>
    </div>
  );

  const previewMap = venueId ? editorZonesToVenueMap(venueId, bgImageUrl, bgRotation, zones) : null;

  // Unified mode renders its own layout, so the read-only banner has to be shared
  // instead of living only in the classic toolbar branch.
  const lockBanner = mapLocked ? (
    <div
      role="status"
      className="flex flex-wrap items-start gap-2 border-b border-amber-500/30 bg-amber-500/10 px-5 py-3 text-xs text-amber-200"
    >
      <Lock className="mt-0.5 h-4 w-4 shrink-0" />
      <span className="min-w-0 font-semibold">
        {mapLockReason ?? 'Sơ đồ đang ở trạng thái bất biến theo server.'}
      </span>
    </div>
  ) : null;

  const mapAlerts = (
    <>
      {backgroundError && (
        <div
          role="alert"
          className="border-b border-red-500/30 bg-red-500/10 px-5 py-2 text-xs text-red-200"
        >
          {backgroundError}
        </div>
      )}
      {draftStorageWarning && (
        <div
          role="alert"
          className="flex items-center gap-2 border-b border-amber-500/30 bg-amber-500/10 px-5 py-2 text-xs text-amber-200"
        >
          <AlertTriangle className="h-4 w-4 shrink-0 text-amber-400" />
          <span>{draftStorageWarning}</span>
        </div>
      )}
      {conflictMessage && (
        <div
          role="alert"
          className="flex flex-wrap items-center gap-3 border-b border-amber-500/30 bg-amber-500/10 px-5 py-2 text-xs text-amber-200"
        >
          <span className="min-w-0 flex-1">{conflictMessage}</span>
          {isDirectVenueMode && (
            <button
              type="button"
              onClick={refreshRevisionAndKeepEdits}
              disabled={mapLocked || saving}
              className="rounded border border-emerald-400/50 px-2 py-1 font-semibold text-emerald-300 hover:bg-emerald-400/10"
            >
              Cập nhật revision & giữ bản sửa
            </button>
          )}
          <button
            type="button"
            onClick={rebaseFromLive}
            disabled={mapLocked || saving}
            className="rounded border border-sky-400/50 px-2 py-1 font-semibold hover:bg-sky-400/10"
          >
            Rebase từ live
          </button>
          <button
            type="button"
            onClick={() => navigate(0)}
            disabled={tokenConflict}
            className="rounded border border-amber-400/50 px-2 py-1 font-semibold hover:bg-amber-400/10"
          >
            Tải lại
          </button>
          <button
            type="button"
            onClick={discardConflictDraft}
            className="rounded border border-red-400/50 px-2 py-1 font-semibold hover:bg-red-400/10"
          >
            {tokenConflict ? 'Tải bản mới & bỏ nháp' : 'Bỏ bản nháp'}
          </button>
        </div>
      )}
    </>
  );

  if (isUnifiedMode) {
    const selectedShow = shows.find((s) => s.showId === selectedShowId);
    const design = editorMode === 'design';
    const preview = editorMode === 'preview';
    const drawing = design && tool === 'draw';
    const date = showDate(selectedShow?.startAt);
    const draft = drawingZone ?? zoneDraft(zones, showTickets);
    const pending = saving || switching || pendingFile !== null;
    const unsaved = dirty || showDirty;
    const saved = isDirectVenueMode
      ? !unsaved && !!expectedVersion
      : !!selectedShow && hasShowMap(selectedShow) && !showHasDraft;
    const openShows = shows.filter((s) => s.status !== 2 && s.status !== 3);
    const remaining = openShows.filter((s) => !hasShowMap(s)).length;
    const config = summarizeMap(zones, showTickets);
    const ready = saved && !config.issues.length;
    const canCopy =
      ready && openShows.length > 1 && !mapLocked && eventStatus === 0 && zones.length > 0;
    const total = openShows.reduce((n, s) => n + ticketCount(s.ticketTypes), 0);
    const totalSeats = zones.reduce((n, z) => n + zoneSeatCapacity(z), 0);
    const needsSave = unsaved || (isDirectVenueMode && !saved);
    const goBack = async () => {
      if (pending || drawing) return;
      if (isDirectVenueMode) {
        if (
          unsaved &&
          draftStorageWarning &&
          !(await confirm({
            title: 'Rời sơ đồ mẫu?',
            description: 'Trình duyệt không lưu được bản nháp. Nếu rời đi, bạn sẽ mất thay đổi.',
            confirmLabel: 'Rời đi',
            cancelLabel: 'Ở lại',
          }))
        )
          return;
        navigate('/my-events/venues');
        return;
      }
      if (unsaved && !(await handleSaveDraft())) return;
      if (eventId && (returnStep === '2' || returnStep === '4')) {
        navigate(
          '/edit/' +
            encodeURIComponent(eventId) +
            '?step=' +
            returnStep +
            (selectedShowId ? '&showId=' + encodeURIComponent(selectedShowId) : '')
        );
      } else navigate('/my-events');
    };
    const backText = isDirectVenueMode
      ? 'Về địa điểm'
      : returnStep === '4'
        ? 'Về kiểm tra'
        : returnStep === '2'
          ? 'Về suất diễn'
          : 'Về sự kiện';
    const beginDraw = () => {
      if (pending || mapLocked || drawing) return;
      setIsRightCollapsed(false);
      setExactSeatMode(false);
      setDrawingZone(zoneDraft(zones, showTickets));
      setSelectedClientId(null);
      setTool('draw');
    };
    const selectZone = (zone: EditorZone) => {
      setSelectedClientId(zone.clientId);
      setExactSeatMode(false);
      setTool('select');
    };
    const changeMode = (mode: typeof editorMode) => {
      if (!drawing) {
        setEditorMode(mode);
        setTool('select');
        setExactSeatMode(false);
      }
    };
    const stageCenter = bounds.length
      ? (Math.min(...bounds.map((b) => b.minX)) + Math.max(...bounds.map((b) => b.maxX))) / 2
      : canvasSize.width / 2;
    const stageTop = (bounds.length ? Math.min(...bounds.map((b) => b.minY)) : 0) - 58 / fitScale;
    const stageWidth = Math.min(402, containerSize.width * 0.6) / fitScale;
    const zoom = (factor: number) => {
      const next = Math.max(ZOOM_MIN, Math.min(ZOOM_MAX, scale * factor));
      const cx = containerSize.width / 2,
        cy = containerSize.height / 2;
      setStagePos(({ x, y }) => ({
        x: cx - ((cx - x) * next) / scale,
        y: cy - ((cy - y) * next) / scale,
      }));
      setScale(next);
    };
    const saveButton = isDirectVenueMode ? (
      <button
        type="button"
        className="sm-btn sm-primary"
        onClick={() => void saveMap()}
        disabled={pending || drawing || mapLocked || tokenConflict}
      >
        {saving ? <Loader2 className="animate-spin" /> : <Save />}
        {saving ? 'Đang lưu…' : 'Lưu sơ đồ'}
      </button>
    ) : (
      <button
        type="button"
        onClick={() => void handleSaveDraft()}
        disabled={pending || drawing || mapLocked || !selectedShowId}
        className="sm-btn"
      >
        <Save /> Lưu nháp
      </button>
    );
    return (
      <main
        className={
          'show-map sm-' +
          editorMode +
          (drawing ? ' sm-drawing' : '') +
          (isDirectVenueMode ? ' sm-template' : '')
        }
      >
        <input
          ref={fileInputRef}
          type="file"
          accept="image/*"
          className="hidden"
          onChange={(e) => {
            const file = e.target.files?.[0];
            if (file) void handleBgFile(file);
            e.target.value = '';
          }}
        />
        <header className="sm-header">
          <button
            type="button"
            className="sm-link sm-back"
            aria-label={backText}
            onClick={() => void goBack()}
            disabled={pending || drawing}
          >
            <ArrowLeft />
            <span className="sm-desktop">{backText}</span>
          </button>
          <div className="sm-title">
            {isDirectVenueMode ? (
              <h1 title={venueName}>Sơ đồ mẫu — {venueName}</h1>
            ) : (
              <>
                <h1>
                  <span className="sm-desktop">Sơ đồ sự kiện</span>
                  <span className="sm-mobile">Sơ đồ suất diễn</span>
                </h1>
                <p>
                  {eventTitle}
                  {eventStatus === 0 && <span className="sm-mobile"> · Bản nháp</span>}
                </p>
              </>
            )}
          </div>
          <span role="status" className={'sm-desktop ' + (needsSave ? 'sm-warn' : 'sm-success')}>
            {needsSave ? <CloudUpload /> : <CloudCheck />}
            {pending
              ? 'Đang xử lý…'
              : unsaved
                ? 'Chưa lưu thay đổi'
                : saved
                  ? isDirectVenueMode
                    ? 'Đã lưu sơ đồ mẫu'
                    : 'Đã lưu suất ' + date
                  : showHasDraft
                    ? 'Đã lưu bản nháp'
                    : 'Chưa lưu sơ đồ'}
          </span>
          {hasShowEditor && !preview && saveButton}
          <details
            className="sm-menu"
            onBlur={(e) => {
              if (!e.currentTarget.contains(e.relatedTarget)) e.currentTarget.open = false;
            }}
            onKeyDown={(e) => {
              if (e.key === 'Escape') e.currentTarget.open = false;
            }}
          >
            <summary className="sm-btn" aria-label="Tùy chọn sơ đồ">
              <Ellipsis />
            </summary>
            <div
              onClick={(e) => {
                const menu = e.currentTarget.closest('details');
                if (menu) menu.open = false;
              }}
            >
              {isDirectVenueMode && jsonActions}
              {hasShowEditor && preview && saveButton}
              {hasShowEditor && preview && (
                <button
                  type="button"
                  onClick={() => {
                    if (reviewRef.current) {
                      reviewRef.current.open = true;
                      reviewRef.current.querySelector('summary')?.focus();
                      reviewRef.current.scrollIntoView({ block: 'nearest' });
                    }
                  }}
                >
                  <Layers />
                  Chi tiết vé
                </button>
              )}
              {hasShowEditor && (
                <button
                  type="button"
                  disabled={pending || drawing || !selectedShowId || mapLocked}
                  onClick={() => void handleSaveShowConfiguration()}
                >
                  <Save /> Lưu cấu hình suất
                </button>
              )}
              {hasShowEditor && preview && (
                <button
                  type="button"
                  disabled={pending || mapLocked}
                  onClick={() => changeMode('design')}
                >
                  <PenTool /> Chỉnh bố cục
                </button>
              )}
              {canCopy && (!preview || !remaining) && (
                <button
                  type="button"
                  onClick={() => setCopyOpen(true)}
                  disabled={pending || drawing}
                >
                  <Copy />
                  Sao chép sang suất khác
                </button>
              )}
              {!preview && (
                <button type="button" onClick={() => setIsRightCollapsed(!isRightCollapsed)}>
                  {isRightCollapsed ? 'Mở rộng panel phải' : 'Thu gọn panel phải'}
                </button>
              )}
              <button type="button" onClick={fitToScreen}>
                <Maximize />
                Căn lại khung
              </button>
            </div>
          </details>
        </header>
        {lockBanner}
        {isDirectVenueMode ? (
          <div className="sm-switch">
            <MapEditorSteps
              template
              editorMode={editorMode}
              onChangeMode={changeMode}
              disabled={pending || drawing}
              hasMap={zones.length > 0}
            />
            <span className="sm-desktop sm-template-hint">
              <MapPin /> Mẫu dùng chung cho địa điểm
            </span>
          </div>
        ) : (
          <ShowSelectorBar
            shows={shows}
            selectedShowId={selectedShowId}
            onSelectShow={handleSelectShow}
            onCreateShow={() => setCreateShowModalOpen(true)}
            onEditShow={() => setEditShowModalOpen(true)}
            onDeleteShow={handleDeleteShowAction}
            editorMode={editorMode}
            onChangeMode={changeMode}
            disabled={pending || mapLocked || drawing}
            hasUnsavedChanges={unsaved}
          />
        )}
        {draftCleanupError && (
          <div
            role="alert"
            className="flex flex-wrap items-center justify-between gap-3 border-b border-amber-500/30 bg-amber-500/10 px-5 py-2 text-xs text-amber-200"
          >
            <span className="min-w-0 flex-1">
              Cấu hình suất đã lưu thành công, nhưng chưa đồng bộ xóa bản nháp trên máy chủ (
              {draftCleanupError}).
            </span>
            <div className="flex items-center gap-2">
              <button
                type="button"
                onClick={() => void handleRetryDraftCleanup()}
                className="rounded bg-amber-500/20 px-2.5 py-1 text-xs font-bold text-amber-300 hover:bg-amber-500/30"
              >
                Thử dọn nháp lại
              </button>
              <button
                type="button"
                onClick={() => {
                  setDraftCleanupError(null);
                  setDraftCleanupTarget(null);
                }}
                className="rounded p-1 text-amber-400 hover:text-white"
              >
                <X className="h-3.5 w-3.5" />
              </button>
            </div>
          </div>
        )}

        {isDirectVenueMode && mapAlerts}
        {hasShowEditor && conflictMessage && (
          <div
            role="alert"
            className="flex flex-wrap items-center gap-3 border-b border-amber-500/30 bg-amber-500/10 px-5 py-2 text-xs text-amber-200"
          >
            <AlertTriangle className="h-4 w-4 shrink-0 text-amber-400" />
            <span className="min-w-0 flex-1">{conflictMessage}</span>
            <button
              type="button"
              onClick={() => setConflictMessage(null)}
              className="rounded border border-amber-400/50 px-2 py-1 font-semibold hover:bg-amber-400/10"
            >
              Đóng
            </button>
          </div>
        )}

        <div className="sm-workspace">
          <section className="sm-board">
            {design ? (
              <CanvasToolbar key={drawing ? 'drawing' : 'design'}>
                {drawing ? (
                  <>
                    <strong style={{ color: draft.color }}>
                      <PenTool /> Đang vẽ {draft.name}
                    </strong>
                    <span>{tempPoints.length / 2} đỉnh</span>
                    <button
                      type="button"
                      className="sm-link sm-push"
                      aria-disabled={!tempPoints.length}
                      onClick={() => setTempPoints((p) => p.slice(0, -2))}
                    >
                      <Undo2 />
                      Hoàn tác
                    </button>
                    <button
                      type="button"
                      className="sm-btn"
                      onClick={() => {
                        cancelDrawing();
                        setTool('select');
                      }}
                    >
                      Hủy
                    </button>
                    <button
                      type="button"
                      className="sm-btn sm-primary"
                      aria-disabled={tempPoints.length < 6}
                      onClick={() => {
                        if (tempPoints.length >= 6) finishPolygon();
                      }}
                    >
                      <Check /> Hoàn tất
                    </button>
                  </>
                ) : (
                  <>
                    <div role="group" aria-label="Chế độ thao tác">
                      {toolButtons.map(({ key, icon: Icon, label, hotkey }) => (
                        <button
                          key={key}
                          type="button"
                          className="sm-link"
                          title={label + ' (' + hotkey + ')'}
                          aria-pressed={tool === key}
                          aria-disabled={pending || mapLocked}
                          onClick={() => {
                            if (!pending && !mapLocked) {
                              if (key === 'draw') beginDraw();
                              else setTool(key);
                            }
                          }}
                        >
                          <Icon />
                          {key === 'draw' ? 'Vẽ khu' : key === 'select' ? 'Chọn' : label}
                        </button>
                      ))}
                    </div>
                    <span role="separator" aria-orientation="vertical" />
                    <div role="group" aria-label="Lịch sử bố cục">
                      <button
                        type="button"
                        className="sm-link"
                        title="Hoàn tác"
                        aria-label="Hoàn tác"
                        aria-disabled={!history.past.length || pending}
                        onClick={() => {
                          if (!pending) restoreLayout();
                        }}
                      >
                        <Undo2 />
                      </button>
                      <button
                        type="button"
                        className="sm-link"
                        title="Làm lại"
                        aria-label="Làm lại"
                        aria-disabled={!history.future.length || pending}
                        onClick={() => {
                          if (!pending) restoreLayout(true);
                        }}
                      >
                        <Redo2 />
                      </button>
                    </div>
                    <button
                      type="button"
                      className="sm-link sm-push"
                      aria-pressed={backgroundOpen}
                      onClick={() => {
                        setIsRightCollapsed(false);
                        setBackgroundOpen(!backgroundOpen);
                      }}
                    >
                      <ImagePlus />
                      Ảnh mặt bằng
                    </button>
                  </>
                )}
              </CanvasToolbar>
            ) : (
              <div className="sm-venue sm-desktop">
                <span>
                  <MapPin />
                  {venueName}
                </span>
                <span>
                  <Layers />
                  {isDirectVenueMode ? 'Sơ đồ mẫu' : 'Bố cục suất ' + date}
                </span>
              </div>
            )}
            <div
              key={preview ? 'preview' : 'edit'}
              className={'sm-canvas overflow-hidden sm-tool-' + tool}
              ref={containerCallbackRef}
              data-testid={preview ? 'show-map-preview' : 'map-canvas-container'}
            >
              {shouldRenderStage && (
                <Stage
                  ref={stageRef}
                  width={containerSize.width}
                  height={containerSize.height}
                  scaleX={scale}
                  scaleY={scale}
                  x={stagePos.x}
                  y={stagePos.y}
                  draggable={!pending && (tool === 'pan' || !design)}
                  listening={!pending}
                  onDragEnd={(e) =>
                    e.target === e.currentTarget &&
                    setStagePos({ x: e.target.x(), y: e.target.y() })
                  }
                  onClick={design && !pending ? handleStageClick : undefined}
                  onTap={design && !pending ? handleStageClick : undefined}
                  onMouseMove={handleStageMouseMove}
                  onWheel={handleWheel}
                >
                  {/* Background Layer */}
                  <Layer listening={false}>
                    {bgImageObj ? (
                      (() => {
                        const rawW = bgImageObj.width;
                        const rawH = bgImageObj.height;
                        const eff = rotatedSize(rawW, rawH, bgRotation);
                        return (
                          <KonvaImage
                            image={bgImageObj}
                            data-role="bg-image"
                            width={rawW}
                            height={rawH}
                            rotation={bgRotation}
                            offsetX={rawW / 2}
                            offsetY={rawH / 2}
                            x={eff.width / 2}
                            y={eff.height / 2}
                          />
                        );
                      })()
                    ) : (
                      <>
                        <Rect
                          x={stageCenter - stageWidth / 2}
                          y={stageTop}
                          width={stageWidth}
                          height={44 / fitScale}
                          cornerRadius={[6, 6, 24, 24].map((radius) => radius / fitScale)}
                          fill="#333a3e"
                        />
                        <KonvaText
                          text="SÂN KHẤU"
                          x={stageCenter - stageWidth / 2}
                          y={stageTop}
                          width={stageWidth}
                          height={44 / fitScale}
                          verticalAlign="middle"
                          fontSize={14 / fitScale}
                          fontStyle="bold"
                          letterSpacing={2 / fitScale}
                          align="center"
                          fill="#f1f4f6"
                        />
                      </>
                    )}
                  </Layer>

                  {/* Zones Layer */}
                  <Layer>
                    {zones.map((zone) => {
                      const isSelected = zone.clientId === selectedClientId;
                      const rect = zoneRectangle(zone.points, fitScale);
                      const ZoneShape = rect ? Rect : Line;
                      return (
                        <ZoneShape
                          key={zone.clientId}
                          {...(rect ?? { points: zone.points, closed: true })}
                          fill={hexToRgba(zone.color, isSelected && design ? 0.21 : 0.14)}
                          stroke={isSelected && design ? '#ffffff' : zone.color}
                          strokeWidth={(isSelected && design ? 2 : 1) / fitScale}
                          lineJoin="round"
                          listening={tool !== 'draw' && tool !== 'addSeat' && !preview}
                          onClick={(e) => {
                            e.cancelBubble = true;
                            if (tool === 'select') setSelectedClientId(zone.clientId);
                          }}
                          onTap={(e) => {
                            e.cancelBubble = true;
                            if (tool === 'select') setSelectedClientId(zone.clientId);
                          }}
                          onMouseEnter={(e) => {
                            if (tool === 'select')
                              e.target
                                .getStage()
                                ?.container()
                                .style.setProperty('cursor', 'pointer');
                          }}
                          onMouseLeave={(e) => {
                            e.target.getStage()?.container().style.removeProperty('cursor');
                          }}
                        />
                      );
                    })}

                    {/* Keep the title clear of saved or generated seats. */}
                    {zones.map((zone) => {
                      const linkedTicket = ticketForZone(zone, showTickets);
                      const b = polygonBBox(zone.points);
                      const width = b.maxX - b.minX;
                      const height = b.maxY - b.minY;
                      const seated = zone.type === 1;
                      const count = seated
                        ? zoneSeatCapacity(zone)
                        : (linkedTicket?.capacity ?? zone.gaCapacity);
                      const caption =
                        zone.name +
                        (seated
                          ? '   ·   ' + count + ' ghế'
                          : '   ·   GA' + (count ? '  ' + count + ' vé' : ''));
                      const { size, y } = editorZoneTitle(
                        b,
                        bounds,
                        seatLayouts.get(zone.clientId)?.firstSeatTop,
                        fitScale,
                        containerSize.width < 500
                      );
                      if (width <= 0 || height <= 0 || size * scale < 8) return null;
                      const crossesBorder = y - size / 2 < b.minY + 1 / fitScale;
                      return (
                        <KonvaText
                          key={zone.clientId}
                          text={width > caption.length * size * 0.55 ? caption : zone.name}
                          fontSize={size}
                          x={b.minX + size / 2}
                          y={y - size * 0.625}
                          width={width - size}
                          height={size * 1.25}
                          wrap="none"
                          ellipsis
                          align="center"
                          verticalAlign="middle"
                          stroke={crossesBorder ? '#111415' : undefined}
                          strokeWidth={crossesBorder ? 4 / fitScale : 0}
                          fillAfterStrokeEnabled
                          fill={zone.color}
                          fontStyle="bold"
                          listening={false}
                        />
                      );
                    })}

                    {/* Vertex anchors for selected zone */}
                    {selectedZone &&
                      design &&
                      !mapLocked &&
                      tool === 'select' &&
                      Array.from({ length: selectedZone.points.length / 2 }, (_, i) => (
                        <Circle
                          key={`${selectedZone.clientId}-anchor-${i}`}
                          x={selectedZone.points[i * 2]}
                          y={selectedZone.points[i * 2 + 1]}
                          radius={6 / fitScale}
                          fill="#ffffff"
                          stroke={selectedZone.color}
                          strokeWidth={2 / fitScale}
                          draggable={!pending}
                          hitStrokeWidth={12 / fitScale}
                          onDragStart={() => {
                            movingAnchor.current = true;
                            anchorDragRef.current = {
                              clientId: selectedZone.clientId,
                              vertexIndex: i,
                            };
                          }}
                          onDragMove={(e) =>
                            handleAnchorDragMove(selectedZone.clientId, i, e.target)
                          }
                          onDragEnd={() =>
                            handleAnchorDragEnd(
                              anchorDragRef.current?.clientId ?? selectedZone.clientId
                            )
                          }
                        />
                      ))}
                  </Layer>

                  <Layer>
                    {zones.flatMap((zone) => {
                      const layout = seatLayouts.get(zone.clientId);
                      if (!layout) return [];
                      const { rows, radius: r } = layout;
                      const interactive =
                        design &&
                        exactSeatMode &&
                        zone === selectedZone &&
                        tool === 'select' &&
                        !mapLocked &&
                        !pending;
                      const nodes = rows.flatMap((row) =>
                        row.seats.flatMap((seat) => {
                          const key = zone.clientId + ':' + row.label + ':' + seat.n;
                          const { x, y } = seat;
                          const color = seat.active ? zone.color : '#fb7185';
                          const toggle = () => toggleSeat(zone.clientId, row.label, seat.n);
                          const shape = (
                            <Rect
                              key={key}
                              x={x - r}
                              y={y - r}
                              width={r * 2}
                              height={r * 2}
                              cornerRadius={[(r * 8) / 15, (r * 8) / 15, r / 3, r / 3]}
                              fill={color}
                              listening={interactive}
                              onClick={toggle}
                              onTap={toggle}
                            />
                          );
                          const number = seat.active ? seat.n : '×';
                          const font = Math.min(14 / fitScale, r * 1.1, (r * 2.8) / number.length);
                          if (font * scale < 6) return [shape];
                          return [
                            shape,
                            <KonvaText
                              key={key + ':n'}
                              x={x - r}
                              y={y - r}
                              width={r * 2}
                              height={r * 2}
                              text={number}
                              fontSize={font}
                              fontStyle="bold"
                              align="center"
                              verticalAlign="middle"
                              wrap="none"
                              fill="#111416"
                              listening={false}
                            />,
                          ];
                        })
                      );
                      for (const { label, x, y, width, size } of layout.markers) {
                        if (size * scale < 6) continue;
                        nodes.push(
                          <KonvaText
                            key={zone.clientId + label + x}
                            x={x}
                            y={y - size / 2}
                            text={label}
                            width={width}
                            fontSize={size}
                            fontStyle="bold"
                            fill={zone.color}
                            align="center"
                            wrap="none"
                            listening={false}
                          />
                        );
                      }
                      return nodes;
                    })}
                  </Layer>
                  {/* Drawing overlay */}
                  <Layer listening={false}>
                    {tempPoints.length > 0 && (
                      <>
                        <Line
                          points={tempPoints}
                          stroke={draft.color}
                          closed={tempPoints.length >= 6}
                          fill={hexToRgba(draft.color, 0.12)}
                          strokeWidth={2 / fitScale}
                          dash={[6 / fitScale, 4 / fitScale]}
                          lineJoin="round"
                        />
                        {tempPoints.length >= 6 &&
                          (() => {
                            const box = polygonBBox(tempPoints);
                            const width = box.maxX - box.minX;
                            const fontSize = Math.min(
                              14 / fitScale,
                              width / Math.max(12, draft.name.length)
                            );
                            if (fontSize * scale < 8) return null;
                            const seats =
                              draft.type === 1
                                ? zoneSeatCapacity(draft) + ' ghế'
                                : 'GA' + (draft.gaCapacity ? '  ' + draft.gaCapacity + ' vé' : '');
                            return (
                              <KonvaText
                                x={box.minX}
                                y={(box.minY + box.maxY - fontSize) / 2}
                                width={width}
                                fontSize={fontSize}
                                align="center"
                                text={draft.name + '  ·  ' + seats}
                                fill={draft.color}
                                fontStyle="bold"
                                listening={false}
                              />
                            );
                          })()}
                        {cursorPos && tempPoints.length >= 2 && (
                          <Line
                            points={[
                              tempPoints[tempPoints.length - 2],
                              tempPoints[tempPoints.length - 1],
                              cursorPos.x,
                              cursorPos.y,
                            ]}
                            stroke={draft.color}
                            strokeWidth={1.5 / fitScale}
                            dash={[4 / fitScale, 4 / fitScale]}
                          />
                        )}
                        {Array.from({ length: tempPoints.length / 2 }, (_, i) => (
                          <Circle
                            key={`temp-${i}`}
                            x={tempPoints[i * 2]}
                            y={tempPoints[i * 2 + 1]}
                            radius={5 / fitScale}
                            fill={draft.color}
                            stroke="#ffffff"
                            strokeWidth={2 / fitScale}
                          />
                        ))}
                      </>
                    )}
                  </Layer>
                </Stage>
              )}

              {!zones.length && !drawing && !bgImageUrl && (
                <div className="sm-empty">
                  <strong>Chưa có khu vực trên sơ đồ</strong>
                  {design && !mapLocked && (
                    <div>
                      <button
                        type="button"
                        className="sm-btn sm-primary"
                        disabled={pending}
                        onClick={beginDraw}
                      >
                        <PenTool /> Vẽ khu đầu tiên
                      </button>
                      <button
                        type="button"
                        className="sm-btn"
                        disabled={pending}
                        onClick={() => fileInputRef.current?.click()}
                      >
                        <ImagePlus /> Tải ảnh nền
                      </button>
                    </div>
                  )}
                </div>
              )}
            </div>
            <div className="sm-zoom">
              <button
                type="button"
                aria-label="Thu nhỏ"
                className="sm-link"
                onClick={() => zoom(1 / 1.2)}
              >
                <Minus />
              </button>
              <span>{Math.round((scale / fitScale) * 100)}%</span>
              <button
                type="button"
                aria-label="Phóng to"
                className="sm-link"
                onClick={() => zoom(1.2)}
              >
                <Plus />
              </button>
              <span role="separator" aria-orientation="vertical" />
              <button type="button" className="sm-link" onClick={fitToScreen}>
                <Maximize /> Vừa khung
              </button>
              <span className="sm-push sm-desktop">
                {design || isDirectVenueMode ? <Layers /> : <Users />}
                {design || isDirectVenueMode
                  ? zones.length + ' khu vực'
                  : config.ga + ' chỗ đứng'}{' '}
                · {drawing ? '1 khu đang vẽ' : totalSeats + ' ghế đánh số'}
              </span>
            </div>
          </section>
          {isRightCollapsed && !preview && !drawing ? (
            <button
              type="button"
              className="sm-link"
              aria-label="Mở bảng thuộc tính"
              onClick={() => setIsRightCollapsed(false)}
            >
              <ChevronLeft />
            </button>
          ) : (
            <aside className="sm-panel" key={editorMode + selectedShowId}>
              {preview && isDirectVenueMode ? (
                <ZoneList
                  zones={zones}
                  selected={null}
                  onSelect={(zone) => {
                    changeMode('design');
                    selectZone(zone);
                    setIsRightCollapsed(false);
                  }}
                />
              ) : preview && selectedShow ? (
                <>
                  <MapReview
                    show={selectedShow}
                    summary={config}
                    preview={previewData?.showId === selectedShowId ? previewData : null}
                    pending={previewLoading}
                    isDraft={eventStatus === 0}
                    saved={saved}
                    remaining={remaining}
                    onEdit={() => changeMode('tickets')}
                    onSelect={(zone) => {
                      selectZone(zone);
                      changeMode('tickets');
                    }}
                  />
                  <details
                    className="sm-more"
                    ref={reviewRef}
                    onToggle={(e) => setShowDetails(e.currentTarget.open)}
                  >
                    <summary>Chi tiết và điều kiện mở bán</summary>
                    <ShowPreviewView
                      preview={previewData ? { ...previewData, validationIssues: [] } : null}
                      map={
                        !showDetails
                          ? null
                          : showHasDraft
                            ? previewMap
                            : (previewData?.map ?? previewMap)
                      }
                      onExit={() => changeMode('tickets')}
                      loading={previewLoading}
                      isDraftPreview={showHasDraft}
                    />
                  </details>
                </>
              ) : (
                <fieldset disabled={pending || mapLocked}>
                  {design ? (
                    <>
                      {!drawing && (
                        <>
                          <div hidden={!backgroundOpen}>
                            <BackgroundCard
                              initiallyOpen
                              resolvedUrl={
                                bgImageMediaId ? scopedBgImageUrl : resolveMapImageUrl(bgImageUrl)
                              }
                              loadError={backgroundError}
                              disabled={saving}
                              uploading={pendingFile === 'image'}
                              bgRotation={bgRotation}
                              onRotate={bgImageObj ? rotateBackground : undefined}
                              onPick={() => fileInputRef.current?.click()}
                              onRemove={() => {
                                if (saving) return;
                                setBgImageObj(null);
                                setBgImageUrl(undefined);
                                setBgRotation(0);
                                setBackgroundError(null);
                                markDirty();
                              }}
                            />
                          </div>
                          {selectedShow &&
                          !hasShowMap(selectedShow) &&
                          !showHasDraft &&
                          venueTemplateMap?.sections.length ? (
                            <p>
                              Sơ đồ mẫu của {venueName || 'địa điểm'}. Khi lưu, chỉ suất {date} sẽ
                              dùng bố cục này.
                            </p>
                          ) : null}
                          <ZoneList
                            zones={zones}
                            tickets={isDirectVenueMode ? undefined : showTickets}
                            selected={selectedZone}
                            onDraw={beginDraw}
                            onSelect={selectZone}
                          />
                        </>
                      )}
                      {drawing ? (
                        <ZoneSetup
                          drawing
                          template={isDirectVenueMode}
                          onFinish={tempPoints.length >= 6 ? finishPolygon : undefined}
                          zone={draft}
                          patch={(patch) => setDrawingZone({ ...draft, ...patch })}
                          onDelete={cancelDrawing}
                          exactSeatMode={false}
                          setExactSeatMode={setExactSeatMode}
                        />
                      ) : (
                        selectedZone && (
                          <ZoneSetup
                            key={selectedZone.clientId}
                            drawing={false}
                            template={isDirectVenueMode}
                            zone={selectedZone}
                            patch={patchSelectedZone}
                            onDelete={() => deleteZone(selectedZone.clientId)}
                            exactSeatMode={exactSeatMode}
                            setExactSeatMode={(next) => {
                              setExactSeatMode(next);
                              if (!next && tool === 'addSeat') setTool('select');
                            }}
                            ticket={ticketForZone(selectedZone, showTickets)}
                          >
                            <ZoneFormCard
                              rowsOnly
                              zone={selectedZone}
                              onPatch={patchSelectedZone}
                              onAddRow={addRow}
                              onPatchRow={patchRow}
                              onRemoveRow={removeRow}
                              onDelete={() => deleteZone(selectedZone.clientId)}
                              addSeatActive={tool === 'addSeat'}
                              onToggleAddSeat={() =>
                                setTool((t) => (t === 'addSeat' ? 'select' : 'addSeat'))
                              }
                            />
                          </ZoneSetup>
                        )
                      )}
                    </>
                  ) : (
                    <TicketAssignments
                      summary={config}
                      zones={zones}
                      onAssign={handleAssignTicketToZoneAction}
                      onUnassign={handleUnassignTicketAction}
                      onSelect={setSelectedClientId}
                    />
                  )}
                  {hasShowEditor && !drawing && (
                    <details className="sm-more" open={!config.active.length && !design}>
                      <summary>Quản lý hạng vé ({showTickets.length})</summary>
                      <ShowTicketsPanel
                        tickets={showTickets}
                        zones={zones}
                        selectedZone={selectedZone}
                        onCreateTicket={() => setCreateTicketModalOpen(true)}
                        onEditTicket={(t) => setEditTicketModalTarget(t)}
                        onDeleteTicket={handleDeleteTicketAction}
                        onToggleSalesMode={handleToggleSalesModeAction}
                        onAssignToSelectedZone={(tId) => {
                          if (selectedZone) {
                            handleAssignTicketToZoneAction(
                              tId,
                              selectedZone.id || selectedZone.clientId
                            );
                          }
                        }}
                        disabled={pending || mapLocked}
                      />
                    </details>
                  )}
                </fieldset>
              )}
            </aside>
          )}
        </div>
        <footer className="sm-footer">
          {isDirectVenueMode ? (
            <>
              {drawing ? (
                <span>Hoàn tất {draft.name} để lưu sơ đồ.</span>
              ) : (
                <button
                  type="button"
                  className="sm-link"
                  disabled={pending}
                  onClick={() => (preview ? changeMode('design') : void goBack())}
                >
                  <ArrowLeft /> {preview ? 'Chỉnh bố cục' : backText}
                </button>
              )}
              <span className="sm-push sm-desktop">
                {drawing
                  ? 'Enter để hoàn tất · Esc để hủy'
                  : 'Lưu mẫu sẽ không thay đổi sơ đồ của các suất đã tạo.'}
              </span>
              {saveButton}
            </>
          ) : drawing ? (
            <>
              <span>
                <Calendar /> Suất {date} · {showTime(selectedShow?.startAt)}
              </span>
              <span className="sm-push">Hoàn tất khu {draft.name} để tiếp tục gắn vé.</span>
            </>
          ) : (
            <>
              <button
                type="button"
                className="sm-link"
                disabled={pending}
                onClick={() => {
                  if (!design && !preview) changeMode('design');
                  else void goBack();
                }}
              >
                <ArrowLeft />
                {!design && !preview ? 'Chỉnh bố cục' : backText}
              </button>
              <span className="sm-push sm-desktop">
                {design
                  ? 'Đã tạo ' + zones.length + ' khu vực cho suất ' + date
                  : !preview
                    ? 'Chỉ lưu thay đổi cho suất ' + date
                    : remaining
                      ? 'Còn ' + remaining + ' suất chưa có sơ đồ'
                      : 'Đã lưu ' +
                        openShows.length +
                        '/' +
                        openShows.length +
                        ' sơ đồ  ·  ' +
                        total +
                        ' vé'}
              </span>
              {design ? (
                <button
                  type="button"
                  className="sm-btn sm-primary"
                  disabled={pending || !selectedShowId}
                  aria-label="Tiếp tục gắn hạng vé"
                  onClick={() => {
                    setIsRightCollapsed(false);
                    changeMode('tickets');
                  }}
                >
                  Tiếp tục gắn vé <ArrowRight />
                </button>
              ) : !preview ? (
                <button
                  type="button"
                  className="sm-btn sm-primary"
                  disabled={pending || !selectedShowId || mapLocked || config.issues.length > 0}
                  onClick={() => {
                    if (saved) changeMode('preview');
                    else void handleSaveShowConfiguration(true);
                  }}
                  aria-label="Lưu và kiểm tra sơ đồ"
                >
                  Lưu và xem trước <ArrowRight />
                </button>
              ) : !saved && !mapLocked ? (
                <button
                  type="button"
                  className="sm-btn sm-primary"
                  disabled={pending}
                  onClick={() => changeMode('tickets')}
                >
                  Kiểm tra cách gắn vé <ArrowRight />
                </button>
              ) : canCopy && remaining ? (
                <button
                  type="button"
                  className="sm-btn sm-primary"
                  disabled={pending}
                  onClick={() => setCopyOpen(true)}
                >
                  Sao chép sang suất khác <Copy />
                </button>
              ) : (
                <button
                  type="button"
                  className="sm-btn sm-primary"
                  disabled={pending}
                  onClick={() => void goBack()}
                >
                  {returnStep === '4' ? 'Về kiểm tra bản nháp' : backText} <ArrowRight />
                </button>
              )}
            </>
          )}
        </footer>
        {copyOpen && eventId && selectedShowId && canCopy && (
          <CopyShowMapDialog
            eventId={eventId}
            sourceShowId={selectedShowId}
            draftShowIds={[...perShowDraftsRef.current.keys()]}
            onClose={() => setCopyOpen(false)}
            onSaved={(results) => {
              for (const result of results) perShowDraftsRef.current.delete(result.showId);
              setShows((prev) =>
                prev.map((show) => {
                  const result = results.find((r) => r.showId === show.showId);
                  return result ? { ...committedShow(show, result), showMap: undefined } : show;
                })
              );
            }}
          />
        )}
        {/* Unified Modals */}
        {hasShowEditor && (
          <>
            <CreateShowModal
              isOpen={createShowModalOpen}
              onClose={() => setCreateShowModalOpen(false)}
              onSubmit={handleCreateShowSubmit}
              loading={saving}
            />
            <EditShowModal
              isOpen={editShowModalOpen}
              show={selectedShow ?? null}
              onClose={() => setEditShowModalOpen(false)}
              onSubmit={handleUpdateShowScheduleSubmit}
              loading={saving}
            />
            <CreateTicketModal
              isOpen={createTicketModalOpen}
              onClose={() => setCreateTicketModalOpen(false)}
              onSubmit={handleCreateTicketSubmit}
              loading={saving}
            />
            <EditTicketModal
              isOpen={Boolean(editTicketModalTarget)}
              ticket={editTicketModalTarget}
              onClose={() => setEditTicketModalTarget(null)}
              onSubmit={handleUpdateTicketSubmit}
              loading={saving}
            />
            <ShowSwitchConfirmModal
              isOpen={Boolean(switchConfirmTargetShowId)}
              onSaveDraftAndSwitch={async () => {
                const success = await handleSaveDraft();
                if (success && switchConfirmTargetShowId) {
                  void applyShow(switchConfirmTargetShowId, false);
                  setSwitchConfirmTargetShowId(null);
                }
              }}
              onDiscardAndSwitch={() => {
                if (switchConfirmTargetShowId) {
                  void applyShow(switchConfirmTargetShowId, true);
                }
                setSwitchConfirmTargetShowId(null);
              }}
              onStay={() => setSwitchConfirmTargetShowId(null)}
            />
          </>
        )}
      </main>
    );
  }

  return (
    <OrganizerLayout
      activeItem="events"
      hideSidebar={true}
      title={
        <div className="flex items-center gap-2.5">
          <button
            type="button"
            onClick={() => navigate('/my-events')}
            className="grid h-8 w-8 shrink-0 place-items-center rounded-lg border border-[#1f2937] text-[#9ca3af] hover:border-[#374151] hover:text-white transition"
            title="Thoát về danh sách"
            aria-label="Thoát về danh sách"
          >
            <ArrowLeft className="h-4 w-4" />
          </button>
          <span className="block truncate text-sm font-bold text-white">
            {`Sơ đồ chỗ ngồi${eventTitle ? ` — ${eventTitle}` : ''}`}
            {dirty && (
              <span className="ml-2 rounded bg-amber-500/15 px-1.5 py-0.5 text-[10px] font-bold text-amber-400">
                Chưa lưu
              </span>
            )}
            {versionSyncPending && (
              <span className="ml-1 text-[10px] text-amber-300">Đang đồng bộ version</span>
            )}
          </span>
        </div>
      }
      headerActions={headerActions}
      onCreateEvent={() => undefined}
      onNavigateAccount={() => navigate('/admin')}
      onLogout={() => navigate('/')}
    >
      <div className="flex min-h-[calc(100vh-64px)] flex-col bg-[#0c0f12]">
        {lockBanner}
        {mapAlerts}
        {/* Toolbar */}
        {!previewMode && (
          <div className="flex flex-wrap items-center gap-2 border-b border-[#1f2937] bg-[#111419] px-5 py-2.5">
            <button
              type="button"
              onClick={() => navigate(`/edit/${eventId}`)}
              className="mr-1 inline-flex items-center gap-1 text-xs text-[#6b7280] transition hover:text-white"
            >
              <ArrowLeft className="h-4 w-4" /> Sự kiện
            </button>

            {toolButtons.map(({ key, icon: Icon, label, hotkey }) => (
              <button
                key={key}
                type="button"
                onClick={() => {
                  if (mapLocked) return;
                  setTool(key);
                  if (key !== 'draw') cancelDrawing();
                }}
                disabled={mapLocked || saving}
                title={`${label} (${hotkey})`}
                className={`inline-flex items-center gap-1.5 rounded-md px-3 py-1.5 text-xs font-bold transition ${
                  tool === key
                    ? 'bg-[#22c55e] text-black'
                    : 'text-[#9ca3af] hover:bg-[#2d323f] hover:text-white'
                }`}
              >
                <Icon className="h-3.5 w-3.5" /> {label}
              </button>
            ))}

            <span className="mx-2 h-5 w-px bg-[#1f2937]" />

            <button
              type="button"
              aria-label="Thu nhỏ"
              onClick={() => setScale((s) => Math.max(ZOOM_MIN, s / 1.2))}
              className="grid h-8 w-8 place-items-center rounded-md text-[#9ca3af] transition hover:bg-[#2d323f] hover:text-white"
            >
              <ZoomOut className="h-4 w-4" />
            </button>
            <span className="min-w-[44px] text-center text-xs font-bold text-[#9ca3af]">
              {Math.round(scale * 100)}%
            </span>
            <button
              type="button"
              aria-label="Phóng to"
              onClick={() => setScale((s) => Math.min(ZOOM_MAX, s * 1.2))}
              className="grid h-8 w-8 place-items-center rounded-md text-[#9ca3af] transition hover:bg-[#2d323f] hover:text-white"
            >
              <ZoomIn className="h-4 w-4" />
            </button>
            <button
              type="button"
              aria-label="Vừa khung"
              onClick={fitToScreen}
              className="grid h-8 w-8 place-items-center rounded-md text-[#9ca3af] transition hover:bg-[#2d323f] hover:text-white"
            >
              <Maximize className="h-4 w-4" />
            </button>
            {bgImageObj && (
              <button
                type="button"
                aria-label={`Xoay ảnh nền (${bgRotation}° → ${(bgRotation + 90) % 360}°)`}
                onClick={rotateBackground}
                title={`Xoay ảnh nền 90° (hiện tại ${bgRotation}°)`}
                disabled={mapLocked}
                className="inline-flex h-8 items-center gap-1.5 rounded-md px-2.5 text-xs font-bold text-[#9ca3af] transition hover:bg-[#2d323f] hover:text-white disabled:cursor-not-allowed disabled:opacity-40"
              >
                <RotateCw className="h-4 w-4" /> {bgRotation}°
              </button>
            )}

            <span className="mx-2 h-5 w-px bg-[#1f2937]" />

            <div
              className="hidden items-center gap-3 text-[11px] text-[#9ca3af] md:flex"
              aria-label="Chú giải trạng thái ghế"
            >
              <span className="inline-flex items-center gap-1.5">
                <span
                  aria-hidden="true"
                  className="h-2.5 w-2.5 rounded-full border border-black bg-white"
                />{' '}
                Ghế bật
              </span>
              <span className="inline-flex items-center gap-1.5">
                <span aria-hidden="true" className="h-2.5 w-2.5 rounded-full bg-[#ff3b4d]" /> Ghế
                tắt
              </span>
            </div>

            <span className="ml-auto hidden text-[11px] text-[#4b5563] lg:inline">
              {tool === 'draw'
                ? 'Click để thêm đỉnh · Enter hoàn tất · Esc hủy'
                : tool === 'addSeat'
                  ? `Click để thêm ghế vào "${selectedZone?.name ?? ''}" · Esc thoát`
                  : 'Cuộn để zoom · kéo để di chuyển khi ở chế độ Di chuyển'}
            </span>
          </div>
        )}

        {/* Main area */}
        {previewMode ? (
          <div className="min-w-0 flex-1 overflow-auto p-5">
            <PreviewPanel
              venueName={venueName}
              map={previewMap}
              onExit={() => setPreviewMode(false)}
              selectedSectionId={previewSectionId}
              onSelectSection={(secId) => {
                setPreviewSectionId(secId);
                if (!secId) {
                  setPreviewTicketId(null);
                  setAssignedSeatIds([]);
                  return;
                }
                const matchingTicket =
                  eventTickets.find((t) => effectiveSectionOf(t) === secId) ??
                  eventTickets[0] ??
                  null;
                const nextTicketId =
                  previewTicketId && eventTickets.some((t) => t.id === previewTicketId)
                    ? previewTicketId
                    : (matchingTicket?.id ?? null);
                setPreviewTicketId(nextTicketId);
                const activeTicket = eventTickets.find((t) => t.id === nextTicketId);
                const pending = nextTicketId
                  ? pendingRelinksRef.current.get(nextTicketId)
                  : undefined;
                const ticketEffectiveSection = activeTicket
                  ? effectiveSectionOf(activeTicket)
                  : undefined;
                const sectionSeatSet = new Set(
                  (previewMap?.sections.find((s) => s.id === secId)?.rows ?? []).flatMap((row) =>
                    (row.seats ?? []).filter((seat) => seat.isActive).map((seat) => seat.id)
                  )
                );
                const rawSeatIds =
                  ticketEffectiveSection === secId
                    ? pending?.seatDefinitionIdsSpecified
                      ? (pending.seatDefinitionIds ?? [])
                      : (activeTicket?.seatDefinitionIds ?? [])
                    : [];
                setAssignedSeatIds(
                  sectionSeatSet.size > 0
                    ? rawSeatIds.filter((seatId) => sectionSeatSet.has(seatId))
                    : rawSeatIds
                );
              }}
              tickets={eventTickets}
              selectedTicketId={previewTicketId}
              onSelectTicket={(ticketId) => {
                setPreviewTicketId(ticketId);
                const activeTicket = eventTickets.find((t) => t.id === ticketId);
                const pending = ticketId ? pendingRelinksRef.current.get(ticketId) : undefined;
                const ticketEffectiveSection = activeTicket
                  ? effectiveSectionOf(activeTicket)
                  : undefined;
                const sectionSeatSet = previewSectionId
                  ? new Set(
                      (
                        previewMap?.sections.find((s) => s.id === previewSectionId)?.rows ?? []
                      ).flatMap((row) =>
                        (row.seats ?? []).filter((seat) => seat.isActive).map((seat) => seat.id)
                      )
                    )
                  : new Set<string>();
                const rawSeatIds =
                  previewSectionId && ticketEffectiveSection === previewSectionId
                    ? pending?.seatDefinitionIdsSpecified
                      ? (pending.seatDefinitionIds ?? [])
                      : (activeTicket?.seatDefinitionIds ?? [])
                    : [];
                setAssignedSeatIds(
                  sectionSeatSet.size > 0
                    ? rawSeatIds.filter((seatId) => sectionSeatSet.has(seatId))
                    : rawSeatIds
                );
              }}
              seatAssignment={
                previewSectionId
                  ? { sectionId: previewSectionId, selectedSeatIds: assignedSeatIds }
                  : undefined
              }
              onSeatAssignmentChange={(nextSeatIds) => {
                if (!previewSectionId) {
                  setAssignedSeatIds(nextSeatIds);
                  return;
                }
                const sectionSeatSet = new Set(
                  (previewMap?.sections.find((s) => s.id === previewSectionId)?.rows ?? []).flatMap(
                    (row) =>
                      (row.seats ?? []).filter((seat) => seat.isActive).map((seat) => seat.id)
                  )
                );
                const scopedSeatIds =
                  sectionSeatSet.size > 0
                    ? nextSeatIds.filter((seatId) => sectionSeatSet.has(seatId))
                    : nextSeatIds;
                setAssignedSeatIds(scopedSeatIds);
                const targetTicketId =
                  previewTicketId ??
                  eventTickets.find((t) => effectiveSectionOf(t) === previewSectionId)?.id ??
                  eventTickets[0]?.id;
                if (!targetTicketId) return;
                if (!previewTicketId) setPreviewTicketId(targetTicketId);
                const zone = zones.find(
                  (z) => z.id === previewSectionId || z.clientId === previewSectionId
                );
                relinkTicket(
                  targetTicketId,
                  zone?.id || undefined,
                  zone?.clientId,
                  zone?.name,
                  scopedSeatIds,
                  true
                );
              }}
            />
          </div>
        ) : (
          <div className="flex flex-1 flex-col overflow-hidden lg:flex-row">
            {/* Canvas */}
            <div
              ref={containerCallbackRef}
              data-testid="map-canvas-container"
              className={`relative min-h-[420px] min-w-0 flex-1 overflow-hidden ${tool === 'pan' ? 'cursor-grab' : tool === 'draw' ? 'cursor-crosshair' : tool === 'addSeat' ? 'cursor-cell' : ''}`}
              style={{ backgroundColor: '#14181f' }}
            >
              {shouldRenderStage && (
                <Stage
                  ref={stageRef}
                  width={containerSize.width}
                  height={containerSize.height}
                  scaleX={scale}
                  scaleY={scale}
                  x={stagePos.x}
                  y={stagePos.y}
                  draggable={!mapLocked && !saving && tool === 'pan'}
                  listening={!mapLocked && !saving}
                  onDragEnd={(e) =>
                    e.target === e.currentTarget &&
                    setStagePos({ x: e.target.x(), y: e.target.y() })
                  }
                  onClick={handleStageClick}
                  onTap={handleStageClick}
                  onMouseMove={handleStageMouseMove}
                  onWheel={handleWheel}
                >
                  {/* Background */}
                  <Layer listening={false}>
                    {bgImageObj ? (
                      (() => {
                        // Vẽ ảnh với góc xoay quanh tâm; tâm được đặt sao cho
                        // bounding box xoay khớp [0..W']×[0..H'] của canvas.
                        const rawW = bgImageObj.width;
                        const rawH = bgImageObj.height;
                        const eff = rotatedSize(rawW, rawH, bgRotation);
                        return (
                          <KonvaImage
                            image={bgImageObj}
                            data-role="bg-image"
                            width={rawW}
                            height={rawH}
                            rotation={bgRotation}
                            offsetX={rawW / 2}
                            offsetY={rawH / 2}
                            x={eff.width / 2}
                            y={eff.height / 2}
                          />
                        );
                      })()
                    ) : (
                      <>
                        <Line
                          points={[0, 24, canvasSize.width, 24]}
                          stroke="#1f2937"
                          strokeWidth={1}
                        />
                        <KonvaStagePlaceholder width={canvasSize.width} />
                      </>
                    )}
                  </Layer>

                  {/* Zones */}
                  <Layer>
                    {zones.map((zone) => {
                      const isSelected = zone.clientId === selectedClientId;
                      return (
                        <Line
                          key={zone.clientId}
                          points={zone.points}
                          closed
                          fill={hexToRgba(zone.color, isSelected ? 0.55 : 0.35)}
                          stroke={isSelected ? '#ffffff' : zone.color}
                          strokeWidth={isSelected ? 3 : 2}
                          shadowColor={isSelected ? zone.color : undefined}
                          shadowBlur={isSelected ? 12 : 0}
                          onClick={(e) => {
                            e.cancelBubble = true;
                            if (tool === 'select') setSelectedClientId(zone.clientId);
                          }}
                          onTap={(e) => {
                            e.cancelBubble = true;
                            if (tool === 'select') setSelectedClientId(zone.clientId);
                          }}
                          onMouseEnter={(e) => {
                            if (tool === 'select')
                              e.target
                                .getStage()
                                ?.container()
                                .style.setProperty('cursor', 'pointer');
                          }}
                          onMouseLeave={(e) => {
                            e.target.getStage()?.container().style.removeProperty('cursor');
                          }}
                        />
                      );
                    })}

                    {/* Vertex anchors cho zone được chọn */}
                    {selectedZone &&
                      tool === 'select' &&
                      Array.from({ length: selectedZone.points.length / 2 }, (_, i) => (
                        <Circle
                          key={`${selectedZone.clientId}-anchor-${i}`}
                          x={selectedZone.points[i * 2]}
                          y={selectedZone.points[i * 2 + 1]}
                          radius={6}
                          fill="#ffffff"
                          stroke={selectedZone.color}
                          strokeWidth={2}
                          draggable={!mapLocked}
                          hitStrokeWidth={12}
                          onMouseDown={() => {
                            anchorDragRef.current = {
                              clientId: selectedZone.clientId,
                              vertexIndex: i,
                            };
                          }}
                          onDragMove={(e) =>
                            handleAnchorDragMove(selectedZone.clientId, i, e.target)
                          }
                          onDragEnd={() =>
                            handleAnchorDragEnd(
                              anchorDragRef.current?.clientId ?? selectedZone.clientId
                            )
                          }
                        />
                      ))}
                  </Layer>

                  {/* Seat grid — hiển thị ghế theo chuẩn booking:
                    ghế trắng (#f8fafc) còn trống/bật, đỏ (#ff3b4d) tắt/vô hiệu hóa, viền #0f172a */}
                  <Layer>
                    {zones.flatMap((zone) => {
                      if (zone.type !== 1) return [];
                      const interactive =
                        zone.clientId === selectedClientId &&
                        tool === 'select' &&
                        !previewMode &&
                        !mapLocked;
                      const rows = displaySeatRows(zone);
                      const seatRadius = computeSeatRadius(rows, fitScale);
                      const seatStrokeWidth = Math.min(
                        1 / fitScale,
                        Math.max(0.5, seatRadius * 0.2)
                      );
                      return rows.flatMap((row) =>
                        row.seats
                          .filter((seat) => seat.positioned !== false)
                          .map((seat) => (
                            <Circle
                              key={`${zone.clientId}:${row.label}:${seat.n}`}
                              x={seat.x}
                              y={seat.y}
                              radius={seatRadius}
                              fill={seat.active ? '#f8fafc' : '#ff3b4d'}
                              stroke={
                                interactive && seat.active ? zone.color || '#22c55e' : '#0f172a'
                              }
                              strokeWidth={seatStrokeWidth}
                              opacity={
                                selectedClientId === null || zone.clientId === selectedClientId
                                  ? 0.95
                                  : 0.55
                              }
                              listening={interactive}
                              onClick={(e) => {
                                e.cancelBubble = true;
                                toggleSeat(zone.clientId, row.label, seat.n);
                              }}
                              onTap={(e) => {
                                e.cancelBubble = true;
                                toggleSeat(zone.clientId, row.label, seat.n);
                              }}
                            />
                          ))
                      );
                    })}
                  </Layer>

                  <Layer listening={false}>
                    {/* Số ghế hiển thị khi phóng to (chuẩn booking: chữ trắng viền đen) */}
                    {seatedZoneLabels.flatMap(({ clientId, seats, seatRadius }) => {
                      if (scale * seatRadius < 4.5) return [];
                      const fontSize = Math.min(7 / fitScale, seatRadius * 1.05);
                      const strokeWidth = Math.min(0.6 / fitScale, fontSize * 0.12);
                      return seats.map(({ rowLabel, seatNumber, x, y }) => {
                        const labelWidth = Math.max(
                          seatRadius * 2,
                          seatNumber.length * fontSize * 0.75 + 4
                        );
                        const labelHeight = Math.max(seatRadius * 1.6, fontSize * 1.3);
                        return (
                          <KonvaText
                            key={`${clientId}:${rowLabel}:${seatNumber}:label`}
                            x={x - labelWidth / 2}
                            y={y - labelHeight / 2}
                            width={labelWidth}
                            height={labelHeight}
                            text={seatNumber}
                            fontSize={fontSize}
                            fontStyle="bold"
                            align="center"
                            verticalAlign="middle"
                            fill="#ffffff"
                            stroke="#111827"
                            strokeWidth={strokeWidth}
                            lineJoin="round"
                            listening={false}
                          />
                        );
                      });
                    })}

                    {/* Nhãn hàng ghế bên cạnh khu vực (chuẩn booking: chữ trắng bóng đen) */}
                    {seatedZoneLabels.flatMap(({ clientId, rowMarkers, rightEdge }) => {
                      if (rowMarkers.length === 0) return [];
                      const labelWidth =
                        Math.max(24, ...rowMarkers.map(({ rowLabel }) => rowLabel.length * 7 + 4)) /
                        fitScale;
                      const columnX = rightEdge + 10 / fitScale;
                      return rowMarkers.map(({ rowLabel, y }) => (
                        <KonvaText
                          key={`${clientId}:row:${rowLabel}`}
                          x={columnX}
                          y={y - 7 / fitScale}
                          width={labelWidth}
                          height={14 / fitScale}
                          text={rowLabel}
                          fontSize={10 / fitScale}
                          fontStyle="bold"
                          align="left"
                          verticalAlign="middle"
                          fill="#ffffff"
                          shadowColor="#000000"
                          shadowBlur={2 / fitScale}
                          shadowOpacity={0.9}
                          listening={false}
                        />
                      ));
                    })}
                  </Layer>

                  {/* Draw overlay */}
                  <Layer listening={false}>
                    {tempPoints.length > 0 && (
                      <>
                        <Line
                          points={tempPoints}
                          stroke="#6366f1"
                          strokeWidth={2}
                          dash={[6, 4]}
                          lineJoin="round"
                        />
                        {cursorPos && tempPoints.length >= 2 && (
                          <Line
                            points={[
                              tempPoints[tempPoints.length - 2],
                              tempPoints[tempPoints.length - 1],
                              cursorPos.x,
                              cursorPos.y,
                            ]}
                            stroke="#10b981"
                            strokeWidth={1.5}
                            dash={[4, 4]}
                          />
                        )}
                        {Array.from({ length: tempPoints.length / 2 }, (_, i) => (
                          <Circle
                            key={`temp-${i}`}
                            x={tempPoints[i * 2]}
                            y={tempPoints[i * 2 + 1]}
                            radius={5}
                            fill="#6366f1"
                            stroke="#ffffff"
                            strokeWidth={2}
                          />
                        ))}
                      </>
                    )}
                  </Layer>
                </Stage>
              )}

              {/* Draw helper box */}
              {tool === 'draw' && (
                <div className="absolute bottom-4 left-1/2 flex -translate-x-1/2 items-center gap-3 rounded-full bg-black/80 px-4 py-2 text-xs text-white shadow-lg">
                  <span>{tempPoints.length / 2} đỉnh</span>
                  <button
                    type="button"
                    disabled={tempPoints.length < 6}
                    onClick={finishPolygon}
                    className="rounded-full bg-[#22c55e] px-3 py-1 text-[11px] font-bold text-black disabled:opacity-40"
                  >
                    Hoàn tất (Enter)
                  </button>
                  <button
                    type="button"
                    onClick={() => {
                      cancelDrawing();
                      setTool('select');
                    }}
                    className="rounded-full border border-white/30 px-3 py-1 text-[11px] font-bold text-white/90"
                  >
                    Hủy (Esc)
                  </button>
                </div>
              )}
            </div>

            {/* Sidebar */}
            {isRightCollapsed ? (
              <aside
                data-testid="venue-right-sidebar-rail"
                className="flex w-11 shrink-0 flex-col items-center border-l border-[#1f2937] bg-[#111419] py-3 gap-3 z-10"
              >
                <button
                  type="button"
                  onClick={() => setIsRightCollapsed(false)}
                  aria-label="Mở rộng panel phải"
                  title="Mở rộng bảng thuộc tính"
                  className="grid h-8 w-8 place-items-center rounded-lg text-[#9ca3af] hover:bg-[#1f2937] hover:text-white transition"
                >
                  <ChevronLeft className="h-4 w-4" />
                </button>
              </aside>
            ) : (
              <aside className="w-full min-w-0 shrink-0 overflow-y-auto border-l border-[#1f2937] bg-[#111419] p-4 lg:w-[320px]">
                <div className="mb-3 flex items-center justify-between border-b border-[#1f2937] pb-2">
                  <span className="text-[11px] font-black uppercase tracking-wider text-[#9ca3af]">
                    Bảng thuộc tính
                  </span>
                  <button
                    type="button"
                    onClick={() => setIsRightCollapsed(true)}
                    aria-label="Thu gọn panel phải"
                    title="Thu gọn bảng thuộc tính (tăng không gian vẽ)"
                    className="grid h-7 w-7 place-items-center rounded-md text-[#9ca3af] hover:bg-[#1f2937] hover:text-white transition"
                  >
                    <ChevronRight className="h-4 w-4" />
                  </button>
                </div>

                {/* 1. Zone Properties - Prominent at Top */}
                <fieldset disabled={mapLocked || saving} className="min-w-0 border-0 p-0">
                  <ZoneFormCard
                    zone={selectedZone}
                    onPatch={patchSelectedZone}
                    onAddRow={addRow}
                    onPatchRow={patchRow}
                    onRemoveRow={removeRow}
                    onDelete={() => selectedZone && deleteZone(selectedZone.clientId)}
                    tickets={eventTickets}
                    effectiveSectionOf={effectiveSectionOf}
                    capacityValidationUnavailable={mixedAssignedVersions}
                    onRelinkTicket={relinkTicket}
                    addSeatActive={tool === 'addSeat'}
                    onToggleAddSeat={() => setTool((t) => (t === 'addSeat' ? 'select' : 'addSeat'))}
                  />
                </fieldset>

                {/* 2. Background Floorplan - Collapsible Accordion */}
                <BackgroundCard
                  resolvedUrl={bgImageMediaId ? scopedBgImageUrl : resolveMapImageUrl(bgImageUrl)}
                  loadError={backgroundError}
                  disabled={mapLocked || saving}
                  uploading={pendingFile === 'image'}
                  bgRotation={bgRotation}
                  onRotate={bgImageObj ? rotateBackground : undefined}
                  onPick={() => fileInputRef.current?.click()}
                  onRemove={() => {
                    if (mapLocked || saving) return;
                    setBgImageObj(null);
                    setBgImageUrl(undefined);
                    setBgRotation(0);
                    setBackgroundError(null);
                    markDirty();
                  }}
                />
                <input
                  ref={fileInputRef}
                  type="file"
                  accept="image/*"
                  className="hidden"
                  onChange={(e) => {
                    const file = e.target.files?.[0];
                    if (file) void handleBgFile(file);
                    e.target.value = '';
                  }}
                />

                {/* 3. Zone List Card - Bottom secondary list */}
                <fieldset disabled={mapLocked || saving} className="min-w-0 border-0 p-0">
                  <ZoneListCard
                    zones={zones}
                    selectedClientId={selectedClientId}
                    onSelect={setSelectedClientId}
                    onFocus={(zone) => {
                      setSelectedClientId(zone.clientId);
                      const position = focusOnPolygon(stageRef.current, zone.points, containerSize);
                      if (position) setStagePos(position);
                    }}
                    onDelete={deleteZone}
                  />
                </fieldset>

                <p className="mt-4 rounded-lg border border-accent/20 bg-accent/5 px-3 py-2.5 text-[11px] leading-relaxed text-[#9ca3af]">
                  Sau khi lưu, dùng ID khu vực làm Seat map section khi tạo hạng vé Reserved
                  Seating. Khách hàng sẽ thấy đúng sơ đồ này ở trang sự kiện.
                </p>
              </aside>
            )}
          </div>
        )}
      </div>
    </OrganizerLayout>
  );
}

// ============================================================
// Sub-components
// ============================================================

/** Placeholder "SÂN KHẤU" khi chưa có ảnh nền (theo tinh thần STAGE text của PoC). */
function KonvaStagePlaceholder({ width }: { width: number }) {
  return <KonvaText x={width / 2 - 40} y={40} text="SÂN KHẤU" fontSize={18} fill="#4b5563" />;
}

function BackgroundCard({
  initiallyOpen = false,
  resolvedUrl,
  loadError,
  disabled,
  uploading,
  bgRotation,
  onRotate,
  onPick,
  onRemove,
}: {
  initiallyOpen?: boolean;
  resolvedUrl?: string;
  loadError?: string | null;
  disabled?: boolean;
  uploading: boolean;
  bgRotation?: number;
  onRotate?: () => void;
  onPick: () => void;
  onRemove: () => void;
}) {
  const [isOpen, setIsOpen] = useState(initiallyOpen);
  const resolved = resolvedUrl;
  return (
    <section className="mb-4 rounded-xl border border-[#1f2937] bg-[#14181f] p-3">
      <div
        className="flex cursor-pointer items-center justify-between select-none"
        onClick={() => setIsOpen(!isOpen)}
        role="button"
        tabIndex={0}
        onKeyDown={(e) => {
          if (e.key === 'Enter' || e.key === ' ') {
            e.preventDefault();
            setIsOpen(!isOpen);
          }
        }}
        aria-expanded={isOpen}
      >
        <div className="flex items-center gap-2">
          <ImagePlus className="h-4 w-4 text-[#9ca3af]" />
          <h2 className="text-[11px] font-black uppercase tracking-wider text-[#9ca3af]">
            Ảnh mặt bằng
          </h2>
          <span
            className={`rounded-full px-2 py-0.5 text-[10px] font-bold ${
              resolved ? 'bg-[#22c55e]/15 text-[#22c55e]' : 'bg-[#1f2937] text-[#6b7280]'
            }`}
          >
            {resolved ? 'Đã có ảnh' : 'Chưa có'}
          </span>
        </div>
        <div className="flex items-center gap-1">
          <span className="text-[10px] text-[#6b7280]">{isOpen ? 'Thu gọn' : 'Mở rộng'}</span>
          <div className="grid h-6 w-6 place-items-center rounded text-[#9ca3af]">
            {isOpen ? (
              <ChevronUp className="h-3.5 w-3.5" />
            ) : (
              <ChevronDown className="h-3.5 w-3.5" />
            )}
          </div>
        </div>
      </div>

      {loadError && (
        <p
          role="alert"
          className="mt-2 rounded-lg border border-red-500/30 bg-red-500/10 px-2.5 py-2 text-[11px] text-red-200"
        >
          {loadError}
        </p>
      )}

      {isOpen && (
        <div className="mt-3 border-t border-[#1f2937] pt-3">
          {resolved ? (
            <div className="overflow-hidden rounded-xl border border-[#1f2937] bg-[#1c212b]">
              <img src={resolved} alt="Ảnh mặt bằng" className="h-28 w-full object-cover" />
              <div className="flex items-center justify-between px-3 py-2">
                <button
                  type="button"
                  onClick={onPick}
                  disabled={disabled || uploading}
                  className="inline-flex items-center gap-1 text-[11px] font-bold text-[#9ca3af] transition hover:text-[#22c55e] disabled:cursor-not-allowed disabled:opacity-40"
                >
                  <ImagePlus className="h-3.5 w-3.5" /> Đổi ảnh
                </button>
                <button
                  type="button"
                  onClick={onRemove}
                  disabled={disabled}
                  className="inline-flex items-center gap-1 text-[11px] font-bold text-red-400 transition hover:text-red-300 disabled:cursor-not-allowed disabled:opacity-40"
                >
                  <Trash2 className="h-3.5 w-3.5" /> Gỡ ảnh
                </button>
              </div>
              <div className="border-t border-[#1f2937] px-3 py-2">
                <button
                  type="button"
                  onClick={onRotate}
                  disabled={disabled || !onRotate}
                  title="Xoay ảnh nền 90° theo chiều kim đồng hồ — các khu vực vẽ sẵn xoay theo ảnh"
                  className="flex w-full items-center justify-between text-[11px] font-bold text-[#9ca3af] transition hover:text-white disabled:cursor-not-allowed disabled:opacity-40"
                >
                  <span className="inline-flex items-center gap-1">
                    <RotateCw className="h-3.5 w-3.5" /> Xoay ảnh nền
                  </span>
                  <span className="rounded bg-[#262c38] px-1.5 py-0.5 text-[10px] tabular-nums">
                    {bgRotation ?? 0}°
                  </span>
                </button>
              </div>
            </div>
          ) : (
            <button
              type="button"
              onClick={onPick}
              disabled={disabled || uploading}
              className="flex w-full flex-col items-center justify-center gap-2 rounded-xl border border-dashed border-[#1f2937] bg-[#1c212b] px-4 py-6 text-center transition hover:border-[#22c55e]/50 disabled:cursor-not-allowed disabled:opacity-40"
            >
              {uploading ? (
                <Loader2 className="h-5 w-5 animate-spin text-[#22c55e]" />
              ) : (
                <ImagePlus className="h-5 w-5 text-[#6b7280]" />
              )}
              <span className="text-xs font-semibold text-[#9ca3af]">
                {uploading ? 'Đang tải ảnh lên...' : 'Tải ảnh sơ đồ tổng thể (PNG/JPG)'}
              </span>
            </button>
          )}
        </div>
      )}
    </section>
  );
}

function ZoneFormCard({
  zone,
  onPatch,
  onAddRow,
  onPatchRow,
  onRemoveRow,
  onDelete,
  tickets = [],
  effectiveSectionOf,
  capacityValidationUnavailable = false,
  onRelinkTicket,
  addSeatActive = false,
  onToggleAddSeat,
  hideGaCapacity = false,
  rowsOnly = false,
}: {
  hideGaCapacity?: boolean;
  rowsOnly?: boolean;
  zone: EditorZone | null;
  onPatch: (patch: Partial<EditorZone>) => void;
  onAddRow: () => void;
  onPatchRow: (index: number, patch: Partial<EditorZone['rows'][number]>) => void;
  onRemoveRow: (index: number) => void;
  onDelete: () => void;
  /** Hạng vé sự kiện (đã áp pending relinks ở parent) — nguồn liên kết khu vực */
  tickets?: EventTicketLink[];
  effectiveSectionOf?: (ticket: EventTicketLink) => string | undefined;
  capacityValidationUnavailable?: boolean;
  onRelinkTicket?: (
    ticketId: string,
    sectionId: string | undefined,
    sectionClientId?: string,
    sectionName?: string
  ) => void;
  addSeatActive?: boolean;
  onToggleAddSeat?: () => void;
}) {
  if (!zone) {
    return (
      <section className="mb-4 rounded-xl border border-dashed border-[#1f2937] bg-[#1c212b] px-4 py-6 text-center">
        <p className="text-xs text-[#6b7280]">
          Chọn một khu vực trên canvas hoặc bấm <strong className="text-[#9ca3af]">D</strong> để vẽ
          khu vực mới.
        </p>
      </section>
    );
  }

  // ===== Liên kết khu vực ↔ hạng vé + auto-validate capacity =====
  const zoneKey = zone.id || zone.clientId;
  // Loại bỏ ticket trùng id để phép tính sức chứa không bị cộng lặp.
  const uniqueTickets = [...new Map((tickets ?? []).map((t) => [t.id, t] as const)).values()];
  const linkedTickets = uniqueTickets.filter((t) => effectiveSectionOf?.(t) === zoneKey);
  const availableTickets =
    zone.type === 0 ? uniqueTickets.filter((t) => effectiveSectionOf?.(t) !== zoneKey) : [];
  const linkedByShow = new Map<string, number>();
  for (const ticket of linkedTickets) {
    linkedByShow.set(ticket.showId, (linkedByShow.get(ticket.showId) ?? 0) + ticket.capacity);
  }
  // A section can be shared by different shows; capacity is consumed once per
  // show, so the largest show total is the meaningful limit.
  const linkedCapacity = Math.max(0, ...linkedByShow.values());
  const zoneCap =
    zone.type === 0 ? Math.max(0, Math.floor(zone.gaCapacity || 0)) : zoneSeatCapacity(zone);

  const hasPolygon = zone.points.length >= 6;
  const renumberRow = (index: number, pattern: 'sequential' | 'descending' | 'odd' | 'even') => {
    const row = zone.rows[index];
    if (!row) return;
    const seats = row.seats ?? displaySeatRows(zone)[index]?.seats;
    if (!seats?.length) return;
    const descendingOrder =
      pattern === 'descending'
        ? new Map(
            [...seats.keys()]
              .sort((left, right) => seats[left].x - seats[right].x)
              .map((seatIndex, rank) => [seatIndex, rank] as const)
          )
        : new Map<number, number>();
    const numberedSeats = seats.map((seat, seatIndex) => ({
      ...seat,
      n:
        pattern === 'descending'
          ? String(seats.length - (descendingOrder.get(seatIndex) ?? seatIndex))
          : pattern === 'odd'
            ? String((seats.length - seatIndex) * 2 - 1)
            : pattern === 'even'
              ? String((seatIndex + 1) * 2)
              : String(seatIndex + 1),
    }));
    onPatchRow(index, {
      seatCount: numberedSeats.filter((seat) => seat.active).length,
      seats: numberedSeats,
    });
  };
  const hasGaSafetyLimit = zone.type === 0 && zoneCap > 0;
  const overBy = hasGaSafetyLimit || zone.type === 1 ? linkedCapacity - zoneCap : 0;

  return (
    <section className="mb-4 rounded-xl border border-[#1f2937] bg-[#1c212b] p-4">
      {!rowsOnly && (
        <>
          <div className="mb-3 flex items-center justify-between">
            <h2 className="text-[11px] font-black uppercase tracking-wider text-[#6b7280]">
              Thuộc tính khu vực
            </h2>
            <button
              type="button"
              onClick={onDelete}
              className="grid h-7 w-7 place-items-center rounded-md text-red-400 transition hover:bg-red-500/10"
              aria-label="Xóa khu vực"
            >
              <Trash2 className="h-3.5 w-3.5" />
            </button>
          </div>

          <label
            htmlFor="zone-name"
            className="mb-1 block text-[10px] font-bold uppercase text-[#6b7280]"
          >
            Tên
          </label>
          <input
            id="zone-name"
            value={zone.name}
            onChange={(e) => onPatch({ name: e.target.value })}
            className="mb-3 w-full rounded-lg border border-[#1f2937] bg-[#14181f] px-3 py-2 text-xs text-white outline-none transition focus:border-[#22c55e]"
          />

          <label className="mb-1 block text-[10px] font-bold uppercase text-[#6b7280]">Loại</label>
          <div className="mb-3 grid grid-cols-2 gap-2">
            {(
              [
                { value: 1, label: 'Ghế cố định' },
                { value: 0, label: 'Tự do (GA)' },
              ] as const
            ).map(({ value, label }) => (
              <button
                key={value}
                type="button"
                onClick={() =>
                  onPatch(
                    value === 0
                      ? { type: 0, rows: [] }
                      : {
                          type: 1,
                          rows:
                            zone.rows.length > 0
                              ? zone.rows
                              : [{ label: defaultRowLabel(0), seatCount: 0 }],
                        }
                  )
                }
                className={`rounded-lg border px-2 py-2 text-[11px] font-bold transition ${
                  zone.type === value
                    ? 'border-[#22c55e] bg-[#22c55e]/10 text-[#22c55e]'
                    : 'border-[#1f2937] text-[#9ca3af] hover:border-[#22c55e]/40'
                }`}
              >
                {label}
              </button>
            ))}
          </div>
        </>
      )}
      {zone.type === 0 ? (
        hideGaCapacity ? (
          <div className="rounded-lg border border-[#1f2937] bg-[#14181f] p-2.5 text-[11px] text-[#9ca3af]">
            Sức chứa khu GA được xác định tự động theo số lượng vé của loại vé gắn vào khu này.
          </div>
        ) : (
          <>
            <label
              htmlFor="zone-ga-capacity"
              className="mb-1 block text-[10px] font-bold uppercase text-[#6b7280]"
            >
              Sức chứa (GA)
            </label>
            <input
              id="zone-ga-capacity"
              type="number"
              min={0}
              value={zone.gaCapacity}
              onChange={(e) => onPatch({ gaCapacity: Math.max(0, Number(e.target.value) || 0) })}
              className="w-full rounded-lg border border-[#1f2937] bg-[#14181f] px-3 py-2 text-xs text-white outline-none transition focus:border-[#22c55e]"
            />
          </>
        )
      ) : (
        <>
          <div className="mb-1 flex items-center justify-between">
            <label className="block text-[10px] font-bold uppercase text-[#6b7280]">
              Danh sách hàng ghế ({zoneSeatCapacity(zone)} ghế)
            </label>
            <button
              type="button"
              onClick={onAddRow}
              className="inline-flex items-center gap-1 text-[10px] font-bold text-[#22c55e] hover:brightness-125"
            >
              <Plus className="h-3 w-3" /> Thêm hàng
            </button>
          </div>
          <div className="max-h-52 space-y-2 overflow-y-auto pr-1">
            {zone.rows.length === 0 && (
              <p className="rounded-lg border border-[#1f2937] px-3 py-2 text-[11px] text-[#6b7280]">
                Chưa có hàng ghế nào.
              </p>
            )}
            {zone.rows.map((row, index) => (
              <div key={index} className="rounded-lg border border-[#1f2937] p-1.5">
                <div className="flex items-center gap-2">
                  <input
                    aria-label={`Nhãn hàng ${index + 1}`}
                    value={row.label}
                    onChange={(e) => onPatchRow(index, { label: e.target.value })}
                    placeholder="Hàng"
                    className="w-16 shrink-0 rounded-lg border border-[#1f2937] bg-[#14181f] px-2 py-1.5 text-xs text-white outline-none focus:border-[#22c55e]"
                  />
                  <input
                    aria-label={`Số ghế hàng ${row.label}`}
                    type="number"
                    min={0}
                    max={200}
                    value={row.seatCount}
                    onChange={(e) =>
                      onPatchRow(index, {
                        seatCount: Math.max(0, Math.min(200, Number(e.target.value) || 0)),
                      })
                    }
                    disabled={row.seats != null}
                    title={
                      row.seats != null
                        ? hasPolygon
                          ? 'Số ghế được tính từ layout chi tiết; dùng Tạo lại lưới để đổi số lượng.'
                          : 'Số ghế được tính từ các ghế đã đặt vị trí.'
                        : undefined
                    }
                    className="w-full rounded-lg border border-[#1f2937] bg-[#14181f] px-2 py-1.5 text-xs text-white outline-none focus:border-[#22c55e] disabled:cursor-not-allowed disabled:opacity-60"
                  />
                  <button
                    type="button"
                    onClick={() => onRemoveRow(index)}
                    aria-label={`Xóa hàng ${row.label}`}
                    className="grid h-9 w-9 shrink-0 place-items-center rounded text-[#6b7280] transition hover:text-red-400 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[#22c55e]"
                  >
                    <Trash2 className="h-3.5 w-3.5" />
                  </button>
                </div>
                <fieldset
                  disabled={!hasPolygon && !row.seats?.length}
                  className="mt-1.5 flex flex-wrap items-center gap-1.5 disabled:opacity-50"
                >
                  <span className="mr-1 text-[10px] text-[#6b7280]">Đánh số:</span>
                  <button
                    type="button"
                    onClick={() => renumberRow(index, 'sequential')}
                    className="min-h-8 rounded-md border border-[#1f2937] px-2 text-[10px] font-semibold text-[#9ca3af] hover:border-[#22c55e]/50 hover:text-white focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[#22c55e]"
                  >
                    1, 2, 3…
                  </button>
                  <button
                    type="button"
                    onClick={() => renumberRow(index, 'descending')}
                    className="min-h-8 rounded-md border border-[#1f2937] px-2 text-[10px] font-semibold text-[#9ca3af] hover:border-[#22c55e]/50 hover:text-white focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[#22c55e]"
                  >
                    N, N−1, N−2…
                  </button>
                  <button
                    type="button"
                    onClick={() => renumberRow(index, 'odd')}
                    className="min-h-8 rounded-md border border-[#1f2937] px-2 text-[10px] font-semibold text-[#9ca3af] hover:border-[#22c55e]/50 hover:text-white focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[#22c55e]"
                  >
                    Lẻ · ngoài vào giữa
                  </button>
                  <button
                    type="button"
                    onClick={() => renumberRow(index, 'even')}
                    className="min-h-8 rounded-md border border-[#1f2937] px-2 text-[10px] font-semibold text-[#9ca3af] hover:border-[#22c55e]/50 hover:text-white focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[#22c55e]"
                  >
                    Chẵn · giữa ra ngoài
                  </button>
                  {hasPolygon && row.seats != null && (
                    <button
                      type="button"
                      onClick={() => onPatchRow(index, { seats: undefined })}
                      className="min-h-8 rounded-md px-2 text-[10px] font-semibold text-amber-300 hover:bg-amber-300/10 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[#22c55e]"
                    >
                      Tạo lại lưới
                    </button>
                  )}
                </fieldset>
              </div>
            ))}
          </div>
        </>
      )}

      {/* ===== Ghế lẻ: thêm ngoài lưới / tắt-bật bằng click trên canvas ===== */}
      {zone.type === 1 && hasPolygon && (
        <div className="mt-3 rounded-lg border border-[#1f2937] bg-[#14181f] p-2.5">
          <div className="flex items-center justify-between gap-2">
            <span className="text-[10px] font-bold uppercase tracking-wider text-[#6b7280]">
              Ghế lẻ
            </span>
            {onToggleAddSeat && (
              <button
                type="button"
                onClick={onToggleAddSeat}
                className={`inline-flex items-center gap-1 rounded-md px-2 py-1 text-[10px] font-bold transition ${
                  addSeatActive
                    ? 'bg-[#22c55e] text-black'
                    : 'text-[#9ca3af] hover:bg-[#262c38] hover:text-white'
                }`}
              >
                <SquarePlus className="h-3 w-3" /> {addSeatActive ? 'Đang thêm… (Esc)' : 'Thêm ghế'}
              </button>
            )}
          </div>
          <p className="mt-1 text-[10px] leading-relaxed text-[#6b7280]">
            Click lên ghế để <strong className="text-[#9ca3af]">tắt/bật</strong> (ghế xám = ngừng
            bán). &quot;Thêm ghế&quot; đặt ghế mới tại điểm click, vào hàng gần nhất.
          </p>
        </div>
      )}

      {/* ===== Liên kết khu vực ↔ hạng vé ===== */}
      {(onRelinkTicket || tickets.length > 0) && (
        <div className="mt-3 rounded-lg border border-[#38bdf8]/25 bg-[#38bdf8]/5 p-2.5">
          <label className="mb-1.5 flex items-center gap-1 text-[10px] font-bold uppercase tracking-wider text-[#7dd3fc]">
            <MapPin className="h-3 w-3" /> Liên kết hạng vé
          </label>

          {linkedTickets.length > 0 ? (
            <div className="mb-2 flex flex-wrap gap-1.5">
              {linkedTickets.map((ticket) => (
                <span
                  key={ticket.id}
                  className="inline-flex items-center gap-1 rounded-full border border-[#38bdf8]/40 bg-[#0c0f12] px-2 py-0.5 text-[10px] font-bold text-[#e2e8f0]"
                >
                  {ticket.name}
                  <span className="font-normal text-[#7dd3fc]">{ticket.capacity} vé</span>
                  {effectiveSectionOf && onRelinkTicket && (
                    <button
                      type="button"
                      aria-label={`Bỏ liên kết ${ticket.name}`}
                      onClick={() => onRelinkTicket(ticket.id, undefined, undefined)}
                      className="text-[#64748b] transition hover:text-red-400"
                    >
                      <Unlink className="h-3 w-3" />
                    </button>
                  )}
                </span>
              ))}
            </div>
          ) : (
            <p className="mb-2 text-[10px] leading-relaxed text-[#64748b]">
              Chưa gắn hạng vé nào — khu vực sẽ không hiện giá trên trang sự kiện.
            </p>
          )}

          {zone.type === 1 && (
            <p className="mb-2 text-[10px] leading-relaxed text-[#94a3b8]">
              Với khu ghế cố định, hãy chọn khu vực và ghế trong phần Lịch suất diễn. Tại đây chỉ có
              thể gắn hạng vé GA.
            </p>
          )}

          {zone.type === 0 && availableTickets.length > 0 && onRelinkTicket && (
            <select
              value=""
              onChange={(e) => {
                if (e.target.value)
                  onRelinkTicket(e.target.value, zone.id || undefined, zone.clientId, zone.name);
              }}
              className="w-full rounded-md border border-[#1f2937] bg-[#0c0f12] px-2 py-1.5 text-[11px] text-white outline-none focus:border-[#38bdf8] [color-scheme:dark]"
            >
              <option value="">＋ Gắn hạng vé với khu vực này…</option>
              {availableTickets.map((t) => (
                <option key={t.id} value={t.id}>
                  {t.name} · {t.capacity} vé
                </option>
              ))}
            </select>
          )}

          {capacityValidationUnavailable ? (
            <p className="mt-1.5 text-[10px] font-bold text-amber-400">
              ⚠ Các suất đang dùng nhiều map version; kiểm tra sức chứa sẽ do Catalog thực hiện sau
              khi đồng bộ.
            </p>
          ) : (
            <p
              className={`mt-1.5 text-[10px] font-bold ${
                overBy > 0
                  ? 'text-red-400'
                  : linkedCapacity > 0
                    ? 'text-emerald-400'
                    : 'text-[#64748b]'
              }`}
            >
              {overBy > 0
                ? `⚠ Vượt ${overBy.toLocaleString('vi-VN')} chỗ ở một suất — giảm capacity hạng vé hoặc thêm ghế/hàng rồi lưu lại`
                : zone.type === 0 && !hasGaSafetyLimit
                  ? `Sức chứa bán lấy theo hạng vé: ${linkedCapacity.toLocaleString('vi-VN')} vé${linkedCapacity > 0 ? ' ✓' : ''} · địa điểm không khai báo giới hạn vật lý`
                  : `Sức chứa ${zoneCap.toLocaleString('vi-VN')} / suất · hạng vé cần ${linkedCapacity.toLocaleString('vi-VN')}${linkedCapacity > 0 ? ' ✓' : ''}`}
            </p>
          )}
        </div>
      )}

      {!rowsOnly && (
        <>
          <label className="mb-1 mt-3 block text-[10px] font-bold uppercase text-[#6b7280]">
            Màu
          </label>
          <div className="flex items-center gap-2">
            <div className="flex gap-1.5">
              {PRESET_COLORS.map((color) => (
                <button
                  key={color}
                  type="button"
                  aria-label={`Chọn màu ${color}`}
                  onClick={() => onPatch({ color })}
                  className={`h-6 w-6 rounded-full border-2 transition ${
                    zone.color.toLowerCase() === color.toLowerCase()
                      ? 'border-white'
                      : 'border-transparent'
                  }`}
                  style={{ backgroundColor: color }}
                />
              ))}
            </div>
            <input
              type="color"
              value={/^#[0-9a-fA-F]{6}$/.test(zone.color) ? zone.color : '#3b82f6'}
              onChange={(e) => onPatch({ color: e.target.value })}
              className="ml-auto h-7 w-9 cursor-pointer rounded border border-[#1f2937] bg-transparent"
              aria-label="Màu tùy chỉnh"
            />
          </div>
        </>
      )}
    </section>
  );
}

function ZoneListCard({
  zones,
  selectedClientId,
  onSelect,
  onFocus,
  onDelete,
}: {
  zones: EditorZone[];
  selectedClientId: string | null;
  onSelect: (clientId: string) => void;
  onFocus: (zone: EditorZone) => void;
  onDelete: (clientId: string) => void;
}) {
  return (
    <section>
      <h2 className="mb-2 text-[11px] font-black uppercase tracking-wider text-[#6b7280]">
        Khu vực ({zones.length})
      </h2>
      {zones.length === 0 ? (
        <p className="rounded-xl border border-dashed border-[#1f2937] bg-[#1c212b] px-4 py-6 text-center text-xs text-[#6b7280]">
          Chưa có khu vực nào. Bấm <strong className="text-[#9ca3af]">D</strong> để bắt đầu vẽ.
        </p>
      ) : (
        <ul className="space-y-2">
          {zones.map((zone) => {
            const isSelected = zone.clientId === selectedClientId;
            return (
              <li
                key={zone.clientId}
                className={`flex cursor-pointer items-center gap-2 rounded-xl border px-3 py-2.5 transition ${
                  isSelected
                    ? 'border-[#22c55e] bg-[#22c55e]/5'
                    : 'border-[#1f2937] bg-[#1c212b] hover:border-[#2d323f]'
                }`}
                onClick={() => onSelect(zone.clientId)}
              >
                <span
                  aria-hidden
                  className="h-6 w-1.5 shrink-0 rounded-full"
                  style={{ backgroundColor: zone.color }}
                />
                <div className="min-w-0 flex-1">
                  <p className="truncate text-xs font-bold text-white">{zone.name}</p>
                  <p className="text-[10px] text-[#6b7280]">
                    {zone.type === 0
                      ? `Tự do · ${zone.gaCapacity.toLocaleString('vi-VN')} chỗ`
                      : `${zone.rows.length} hàng · ${zoneSeatCapacity(zone)} ghế`}
                    {' · '}
                    {zone.points.length / 2} đỉnh
                  </p>
                </div>
                <button
                  type="button"
                  onClick={(e) => {
                    e.stopPropagation();
                    onFocus(zone);
                  }}
                  aria-label={`Thu nhỏ về khu vực ${zone.name}`}
                  className="grid h-7 w-7 place-items-center rounded-md text-[#6b7280] transition hover:bg-[#2d323f] hover:text-white"
                >
                  <Maximize className="h-3.5 w-3.5" />
                </button>
                <button
                  type="button"
                  onClick={(e) => {
                    e.stopPropagation();
                    onDelete(zone.clientId);
                  }}
                  aria-label={`Xóa khu vực ${zone.name}`}
                  className="grid h-7 w-7 place-items-center rounded-md text-[#6b7280] transition hover:bg-red-500/10 hover:text-red-400"
                >
                  <Trash2 className="h-3.5 w-3.5" />
                </button>
              </li>
            );
          })}
        </ul>
      )}
    </section>
  );
}

function PreviewPanel({
  venueName,
  map,
  onExit,
  selectedSectionId,
  onSelectSection,
  tickets = [],
  selectedTicketId,
  onSelectTicket,
  seatAssignment,
  onSeatAssignmentChange,
}: {
  venueName: string;
  map: VenueMapDto | null;
  onExit: () => void;
  selectedSectionId?: string | null;
  onSelectSection?: (sectionId: string | null) => void;
  tickets?: EventTicketLink[];
  selectedTicketId?: string | null;
  onSelectTicket?: (ticketId: string | null) => void;
  seatAssignment?: { sectionId: string; selectedSeatIds: string[]; unavailableSeatIds?: string[] };
  onSeatAssignmentChange?: (seatDefinitionIds: string[]) => void;
}) {
  if (!map) return null;
  const selectedSection = selectedSectionId
    ? map.sections.find((s) => s.id === selectedSectionId)
    : undefined;
  return (
    <div className="mx-auto max-w-4xl">
      <div className="mb-3 flex flex-wrap items-center justify-between gap-2">
        <p className="text-xs text-[#9ca3af]">
          Xem trước góc nhìn khách hàng{venueName ? ` — ${venueName}` : ''}
        </p>
        <div className="flex flex-wrap items-center gap-2">
          {selectedSection?.type === 1 && tickets.length > 0 && onSelectTicket && (
            <label className="flex items-center gap-2 text-xs text-[#9ca3af]">
              <span>Phân bổ ghế cho vé:</span>
              <select
                aria-label="Hạng vé phân bổ ghế"
                value={selectedTicketId ?? ''}
                onChange={(e) => onSelectTicket(e.target.value || null)}
                className="rounded-lg border border-[#1f2937] bg-[#14181f] px-2.5 py-1 text-xs font-semibold text-white outline-none focus:border-[#22c55e] [color-scheme:dark]"
              >
                {tickets.map((ticket) => (
                  <option key={ticket.id} value={ticket.id}>
                    {ticket.name} ({ticket.capacity} vé)
                  </option>
                ))}
              </select>
            </label>
          )}
          <button
            type="button"
            onClick={onExit}
            className="rounded-lg border border-[#1f2937] px-3 py-1.5 text-xs font-bold text-[#9ca3af] transition hover:text-white"
          >
            Thoát xem trước
          </button>
        </div>
      </div>
      <VenueSeatingMapView
        map={map}
        ticketsBySection={{}}
        height={480}
        selectedSectionId={selectedSectionId}
        onSelectSection={onSelectSection}
        seatAssignment={seatAssignment}
        onSeatAssignmentChange={onSeatAssignmentChange}
        variant="booking"
      />
    </div>
  );
}

// ============================================================
// Utils
// ============================================================

function hexToRgba(hex: string, alpha = 0.4): string {
  let value = hex.replace('#', '');
  if (value.length === 3) {
    value = value
      .split('')
      .map((c) => c + c)
      .join('');
  }
  const r = parseInt(value.substring(0, 2), 16);
  const g = parseInt(value.substring(2, 4), 16);
  const b = parseInt(value.substring(4, 6), 16);
  if ([r, g, b].some(Number.isNaN)) return `rgba(59,130,246,${alpha})`;
  return `rgba(${r}, ${g}, ${b}, ${alpha})`;
}

function focusOnPolygon(
  stage: Konva.Stage | null,
  points: number[],
  containerSize: { width: number; height: number }
): { x: number; y: number } | null {
  if (!stage || points.length < 2 || containerSize.width <= 0 || containerSize.height <= 0)
    return null;
  const bbox = polygonBBox(points);
  const centerX = (bbox.minX + bbox.maxX) / 2;
  const centerY = (bbox.minY + bbox.maxY) / 2;
  const s = typeof stage.scaleX === 'function' ? stage.scaleX() : 1;
  const position = {
    x: containerSize.width / 2 - centerX * s,
    y: containerSize.height / 2 - centerY * s,
  };
  if (typeof stage.position === 'function') stage.position(position);
  if (typeof stage.batchDraw === 'function') stage.batchDraw();
  return position;
}
