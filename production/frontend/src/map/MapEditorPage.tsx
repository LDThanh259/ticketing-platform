import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import {
  ArrowLeft,
  Download,
  Eye,
  Hand,
  ImagePlus,
  Loader2,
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
} from 'lucide-react';
import { useNavigate, useParams } from 'react-router-dom';
import { Image as KonvaImage, Layer, Line, Circle, Stage, Text as KonvaText } from 'react-konva';
import type Konva from 'konva';
import { useToast } from '../components/ui/Toast';
import { catalogApi, uploadMediaFile } from '../shared/catalogApi';
import { mapApi, resolveMapImageUrl, type SaveVenueMapRequest } from '../shared/mapApi';
import OrganizerLayout from '../organizer/OrganizerLayout';
import type { OrganizerNavItem } from '../organizer/OrganizerLayout';
import { LoadingState } from '../components/ui/LoadingState';
import VenueSeatingMapView from './VenueSeatingMapView';
import {
  PRESET_COLORS,
  buildExportPayload,
  countSeatsInsidePolygon,
  defaultRowLabel,
  displaySeatRows,
  editorZoneToRequest,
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

/** Hạng vé của sự kiện (từ getMyEvent) — dùng để liên kết khu vực ↔ hạng vé ngay trong editor. */
interface EventTicketLink {
  id: string;
  name: string;
  capacity: number;
  seatMapSectionId?: string;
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
  const { eventId } = useParams<{ eventId: string }>();
  const navigate = useNavigate();
  const toast = useToast();

  // ── Data ──
  const [loading, setLoading] = useState(true);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [eventTitle, setEventTitle] = useState('');
  const [venueId, setVenueId] = useState<string | null>(null);
  const [venueName, setVenueName] = useState('');
  /** Hạng vé của sự kiện — nguồn cho liên kết khu vực ↔ hạng vé trong editor. */
  const [eventTickets, setEventTickets] = useState<EventTicketLink[]>([]);
  /** Thay đổi liên kết chờ lưu: ticketId → sectionId | undefined (bỏ gắn) */
  const pendingRelinksRef = useRef<Map<string, string | undefined>>(new Map());

  // ── Map state ──
  const [zones, setZones] = useState<EditorZone[]>([]);
  const [bgImageUrl, setBgImageUrl] = useState<string | undefined>(undefined);
  /** Góc xoay ảnh nền (0|90|180|270) — tọa độ zones đã nằm trong hệ SAU xoay. */
  const [bgRotation, setBgRotation] = useState(0);
  /** Version sơ đồ (optimistic concurrency) — trả từ GET/save, gửi lại khi PUT. */
  const [mapVersion, setMapVersion] = useState<string | undefined>(undefined);
  const [selectedClientId, setSelectedClientId] = useState<string | null>(null);
  const [tool, setTool] = useState<Tool>('select');
  const [dirty, setDirty] = useState(false);
  const [saving, setSaving] = useState(false);

  // ── Canvas interaction ──
  const containerRef = useRef<HTMLDivElement>(null);
  const stageRef = useRef<Konva.Stage>(null);
  const [containerSize, setContainerSize] = useState({ width: 900, height: 520 });
  const [bgImageObj, setBgImageObj] = useState<HTMLImageElement | null>(null);
  const [scale, setScale] = useState(1);
  const [stagePos, setStagePos] = useState({ x: 0, y: 0 });
  const [tempPoints, setTempPoints] = useState<number[]>([]);
  const [cursorPos, setCursorPos] = useState<{ x: number; y: number } | null>(null);
  const spacePressedRef = useRef(false);
  const anchorDragRef = useRef<AnchorDragState | null>(null);

  // ── Misc UI ──
  const [previewMode, setPreviewMode] = useState(false);
  const [uploadingBg, setUploadingBg] = useState(false);
  const fileInputRef = useRef<HTMLInputElement>(null);
  const importInputRef = useRef<HTMLInputElement>(null);

  const selectedZone = useMemo(
    () => zones.find((z) => z.clientId === selectedClientId) ?? null,
    [zones, selectedClientId],
  );

  // ============================================================
  // Load event + map
  // ============================================================

  useEffect(() => {
    let cancelled = false;
    const load = async () => {
      setLoading(true);
      setLoadError(null);
      try {
        if (!eventId) throw new Error('Thiếu mã sự kiện.');
        const ev = await catalogApi.getMyEvent(eventId);
        if (cancelled) return;
        setEventTitle(ev.title);
        setEventTickets(
          (ev.shows ?? []).flatMap((s) =>
            (s.ticketTypes ?? []).map((t) => ({
              id: t.id,
              name: t.name,
              capacity: Number(t.capacity) || 0,
              seatMapSectionId: t.seatMapSectionId ?? undefined,
            })),
          ),
        );
        pendingRelinksRef.current.clear();

        if (!ev.venueId) {
          setLoadError(
            ev.mode === 1
              ? 'Sự kiện trực tuyến (Online) không cần sơ đồ chỗ ngồi.'
              : 'Sự kiện chưa có địa điểm. Hãy cập nhật địa điểm trước khi thiết lập sơ đồ.',
          );
          return;
        }

        const vid = ev.venueId.toString();
        setVenueId(vid);
        try {
          const venue = await catalogApi.getVenue(vid);
          if (!cancelled) setVenueName(venue.name);
        } catch {
          /* best-effort */
        }

        const map = await mapApi.getVenueMap(vid);
        if (cancelled) return;
        if (map) {
          setZones(map.sections.map(sectionToEditorZone));
          setBgImageUrl(map.mapImageUrl ?? undefined);
          setBgRotation(((map.mapImageRotation ?? 0) % 360 + 360) % 360);
          setMapVersion(map.mapVersion ?? undefined);
        }
        setDirty(false);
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
  }, [eventId]);

  // ============================================================
  // Canvas sizing + background image
  // ============================================================

  useEffect(() => {
    const el = containerRef.current;
    if (!el) return;
    const update = () =>
      setContainerSize({
        width: el.clientWidth || 900,
        height: Math.max(el.clientHeight || 520, 420),
      });
    update();
    const observer = new ResizeObserver(update);
    observer.observe(el);
    return () => observer.disconnect();
  }, []);

  useEffect(() => {
    const url = resolveMapImageUrl(bgImageUrl);
    if (!url) {
      setBgImageObj(null);
      return;
    }
    let cancelled = false;
    const img = new window.Image();
    // Không đặt crossOrigin — xem ghi chú ở VenueSeatingMapView.
    img.src = url;
    img.onload = () => {
      if (!cancelled) setBgImageObj(img);
    };
    img.onerror = () => {
      if (!cancelled) setBgImageObj(null);
    };
    return () => {
      cancelled = true;
    };
  }, [bgImageUrl]);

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
    const s = Math.min((cw - 48) / canvasSize.width, (ch - 48) / canvasSize.height, 1);
    setScale(Math.max(ZOOM_MIN, s));
    setStagePos({
      x: (cw - canvasSize.width * s) / 2,
      y: (ch - canvasSize.height * s) / 2,
    });
  }, [canvasSize, containerSize]);

  useEffect(() => {
    fitToScreen();
  }, [fitToScreen]);

  // ============================================================
  // Zone CRUD helpers
  // ============================================================

  const markDirty = useCallback(() => setDirty(true), []);

  const patchSelectedZone = useCallback(
    (patch: Partial<EditorZone>) => {
      if (!selectedClientId) return;
      setZones((zs) => zs.map((z) => (z.clientId === selectedClientId ? { ...z, ...patch } : z)));
      markDirty();
    },
    [selectedClientId, markDirty],
  );

  const deleteZone = useCallback((clientId: string) => {
    setZones((zs) => zs.filter((z) => z.clientId !== clientId));
    setSelectedClientId((id) => (id === clientId ? null : id));
    setDirty(true);
  }, []);

  const finishPolygon = useCallback(() => {
    if (tempPoints.length < 6) {
      toast.error('Khu vực cần ít nhất 3 đỉnh để tạo đa giác.');
      return;
    }
    const index = zones.length;
    const zone: EditorZone = {
      clientId: nextClientId(),
      name: `Khu vực ${index + 1}`,
      type: 1,
      points: [...tempPoints],
      color: PRESET_COLORS[index % PRESET_COLORS.length],
      gaCapacity: 0,
      rows: [{ label: defaultRowLabel(0), seatCount: 100 }],
    };
    setZones((zs) => [...zs, zone]);
    setTempPoints([]);
    setSelectedClientId(zone.clientId);
    setTool('select');
    setDirty(true);
    toast.success(`Đã tạo "${zone.name}"`);
  }, [tempPoints, zones.length, toast]);

  const cancelDrawing = useCallback(() => {
    setTempPoints([]);
    setCursorPos(null);
  }, []);

  /**
   * Xoay ảnh nền thêm 90° theo chiều kim đồng hồ. Xoay CẢ polygon của zones
   * quanh khung vẽ để vị trí tương đối giữa khu vực và ảnh giữ nguyên;
   * hệ tọa độ mới có kích thước hoán đổi (90°/270°).
   */
  const rotateBackground = useCallback(() => {
    cancelDrawing();
    setTool((t) => (t === 'draw' || t === 'addSeat' ? 'select' : t));
    const prevH = bgImageObj ? bgImageObj.height : CANVAS_FALLBACK_HEIGHT;
    setZones((zs) =>
      zs.map((z) => ({
        ...z,
        points: z.points.length >= 6 ? rotatePointsOnce(z.points, prevH) : z.points,
        // Ghế layout tay xoay cùng hệ tọa độ để giữ vị trí tương đối
        rows: z.rows.map((row) =>
          row.seats ? { ...row, seats: rotateSeatsOnce(row.seats, prevH) } : row,
        ),
      })),
    );
    setBgRotation((r) => (r + 90) % 360);
    setSelectedClientId(null);
    setDirty(true);
  }, [bgImageObj, cancelDrawing]);

  /** Bật/tắt (xóa/khôi phục) một ghế — tự materialize layout trước khi sửa. */
  const toggleSeat = useCallback(
    (clientId: string, rowLabel: string, seatNumber: string) => {
      setZones((zs) =>
        zs.map((z) => {
          if (z.clientId !== clientId || z.type !== 1) return z;
          const rows = materializeSeatLayout(z);
          return {
            ...z,
            rows: rows.map((row) =>
              row.label === rowLabel && row.seats
                ? {
                    ...row,
                    seats: row.seats.map((s) =>
                      s.n === seatNumber ? { ...s, active: !s.active } : s,
                    ),
                  }
                : row,
            ),
          };
        }),
      );
      setDirty(true);
    },
    [],
  );

  /** Thêm ghế ngoài lưới vào hàng gần điểm click nhất (chế độ addSeat). */
  const addSeatAtPointer = useCallback(
    (pos: { x: number; y: number }) => {
      if (!selectedZone || selectedZone.type !== 1) return;
      const rows = materializeSeatLayout(selectedZone);
      const displayed = displaySeatRows({ ...selectedZone, rows });

      // Chọn hàng gần điểm click nhất. Ưu tiên khoảng cách tới GHẾ gần nhất trong
      // hàng (đoạn thẳng nối các ghế — chính xác cho hàng cong/chéo); hàng chưa có
      // ghế thì fallback về khoảng cách tới "tâm Y" của hàng.
      let bestIndex = 0;
      let bestDistance = Number.POSITIVE_INFINITY;
      displayed.forEach((row, index) => {
        let distance: number;
        if (row.seats.length > 0) {
          distance = Math.min(
            ...row.seats.map(
              (s) => Math.hypot(s.x - pos.x, s.y - pos.y),
            ),
          );
        } else {
          const centerY =
            row.seats.reduce((sum, s) => sum + s.y, 0) / Math.max(1, row.seats.length);
          distance = Math.abs(centerY - pos.y);
        }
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
            rows: rows.map((row, index) => {
              if (index !== bestIndex) return row;
              const seats = [...(row.seats ?? [])];
              seats.push({
                n: nextSeatNumber(row),
                x: Math.round(pos.x * 100) / 100,
                y: Math.round(pos.y * 100) / 100,
                active: true,
              });
              return { ...row, seats };
            }),
          };
        }),
      );
      setDirty(true);
    },
    [selectedZone],
  );

  /** Cập nhật liên kết hạng vé ↔ khu vực trong state chờ (lưu cùng lúc với sơ đồ). */
  const relinkTicket = useCallback((ticketId: string, sectionId: string | undefined) => {
    pendingRelinksRef.current.set(ticketId, sectionId);
    setEventTickets((ts) =>
      ts.map((t) => (t.id === ticketId ? { ...t, seatMapSectionId: sectionId } : t)),
    );
    setDirty(true);
  }, []);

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
    [selectedZone, patchSelectedZone],
  );

  const removeRow = useCallback(
    (index: number) => {
      if (!selectedZone) return;
      patchSelectedZone({ rows: selectedZone.rows.filter((_, i) => i !== index) });
    },
    [selectedZone, patchSelectedZone],
  );

  // ============================================================
  // Background image upload
  // ============================================================

  const handleBgFile = useCallback(
    async (file: File) => {
      setUploadingBg(true);
      try {
        const asset = await uploadMediaFile(file, 'MapDefinition');
        setBgImageUrl(`/api/media/${asset.id}/download`);
        setDirty(true);
        toast.success('Tải ảnh mặt bằng thành công!');
      } catch (err) {
        toast.error(err instanceof Error ? err.message : 'Upload ảnh thất bại!');
      } finally {
        setUploadingBg(false);
      }
    },
    [toast],
  );

  // ============================================================
  // Save / Export / Import
  // ============================================================

  /**
   * Áp dụng pendingRelinks lên danh sách ticket hiện hành để tính toán
   * (state eventTickets đã optimistic, hàm này dùng cho validation).
   */
  const effectiveSectionOf = useCallback(
    (ticket: EventTicketLink): string | undefined =>
      pendingRelinksRef.current.has(ticket.id)
        ? pendingRelinksRef.current.get(ticket.id)
        : ticket.seatMapSectionId,
    [],
  );

  const saveMap = useCallback(async () => {
    if (!venueId) return;
    if (zones.length === 0 && !bgImageUrl) {
      toast.error('Chưa có ảnh nền hoặc khu vực nào để lưu.');
      return;
    }
    const invalid = zones.find((z) => !z.name.trim());
    if (invalid) {
      toast.error('Mỗi khu vực cần có tên trước khi lưu.');
      setSelectedClientId(invalid.clientId);
      return;
    }

    // ===== AUTO-VALIDATE: tổng capacity hạng vé gắn khu vực ≤ sức chứa khu vực =====
    const capacityIssues: string[] = [];
    for (const zone of zones) {
      const zoneCap = zone.type === 0 ? Math.max(0, Math.floor(zone.gaCapacity || 0)) : zoneSeatCapacity(zone);
      const linked = eventTickets.filter((t) => effectiveSectionOf(t) === zone.id);
      const ticketsCap = linked.reduce((sum, t) => sum + t.capacity, 0);
      if (ticketsCap > zoneCap) {
        capacityIssues.push(
          `"${zone.name}": hạng vé cần ${ticketsCap.toLocaleString('vi-VN')} chỗ nhưng khu vực chỉ có ${zoneCap.toLocaleString('vi-VN')}`,
        );
      }
    }
    if (capacityIssues.length > 0) {
      toast.error(['Không thể lưu — số vé vượt sức chứa khu vực:', ...capacityIssues].join('\n'));
      return;
    }

    setSaving(true);
    try {
      const payload: SaveVenueMapRequest = {
        mapImageUrl: bgImageUrl,
        mapImageRotation: bgRotation,
        sections: zones.map(editorZoneToRequest),
        // Optimistic concurrency: gửi version đang chỉnh sửa, server trả 409 nếu lệch
        mapImageVersion: mapVersion,
      };
      const saved = await mapApi.saveVenueMap(venueId, payload);

      // Persist các thay đổi liên kết khu vực ↔ hạng vé (PUT từng hạng vé)
      const relinkFailures: string[] = [];
      for (const [ticketId, seatMapSectionId] of pendingRelinksRef.current) {
        try {
          await catalogApi.updateTicketType(ticketId, {
            seatMapSectionSpecified: true,
            seatMapSectionId,
          });
        } catch {
          const name = eventTickets.find((t) => t.id === ticketId)?.name ?? ticketId;
          relinkFailures.push(name);
        }
      }
      pendingRelinksRef.current.clear();

      // Reload để đồng bộ section/row/seat id do server cấp (stable identity)
      const refreshed = await mapApi.getVenueMap(venueId);
      setZones(refreshed?.sections.map(sectionToEditorZone) ?? []);
      setBgRotation(((refreshed?.mapImageRotation ?? bgRotation) % 360 + 360) % 360);
      setMapVersion(saved.mapVersion ?? refreshed?.mapVersion ?? undefined);
      setSelectedClientId(null);
      setDirty(false);
      if (relinkFailures.length > 0) {
        toast.info(`Đã lưu sơ đồ nhưng không cập nhật được hạng vé: ${relinkFailures.join(', ')}`);
      } else {
        toast.success('Đã lưu sơ đồ chỗ ngồi!');
      }
    } catch (err) {
      // Version conflict: ai đó vừa lưu sơ đồ mới hơn — không ghi đè, cho tải lại
      const conflict = err instanceof Error && err.message.includes('Phiên bản sơ đồ đã thay đổi');
      if (conflict) {
        const reload = window.confirm(
          'Ai đó vừa cập nhật sơ đồ này trong lúc bạn chỉnh sửa. ' +
            'Tải lại sơ đồ mới nhất sẽ làm mất các thay đổi chưa lưu của bạn. Tiếp tục?',
        );
        if (reload) {
          const refreshed = await mapApi.getVenueMap(venueId);
          if (refreshed) {
            setZones(refreshed.sections.map(sectionToEditorZone));
            setBgImageUrl(refreshed.mapImageUrl ?? undefined);
            setBgRotation(((refreshed.mapImageRotation ?? 0) % 360 + 360) % 360);
            setMapVersion(refreshed.mapVersion ?? undefined);
            setSelectedClientId(null);
            setDirty(false);
          }
        }
      } else {
        toast.error(err instanceof Error ? err.message : 'Lưu sơ đồ thất bại!');
      }
    } finally {
      setSaving(false);
    }
  }, [venueId, zones, bgImageUrl, bgRotation, mapVersion, eventTickets, effectiveSectionOf, toast]);

  const exportJson = useCallback(() => {
    const json = JSON.stringify(buildExportPayload(bgImageUrl, bgRotation, zones), null, 2);
    const blob = new Blob([json], { type: 'application/json' });
    const url = URL.createObjectURL(blob);
    const a = document.createElement('a');
    a.href = url;
    a.download = `map_${venueId ?? 'draft'}_${Date.now()}.json`;
    a.click();
    URL.revokeObjectURL(url);
    toast.success('Đã xuất file JSON');
  }, [bgImageUrl, bgRotation, zones, venueId, toast]);

  const importJson = useCallback(
    async (file: File) => {
      try {
        const text = await file.text();
        const data = JSON.parse(text) as ReturnType<typeof buildExportPayload>;
        if (!Array.isArray(data.sections)) throw new Error('Cấu trúc file không hợp lệ.');
        setZones(data.sections.map((s) => ({
          clientId: nextClientId(),
          name: s.name,
          type: s.type,
          points: s.points ? [...s.points] : [],
          color: s.color ?? PRESET_COLORS[0],
          gaCapacity: s.gaCapacity ?? 0,
          rows: (s.rows ?? []).map((r) => ({
            label: r.rowLabel,
            seatCount: r.seatCount,
            seats: (r.seats ?? []).map((st) => ({
              n: st.seatNumber,
              x: st.positionX ?? 0,
              y: st.positionY ?? 0,
              active: st.isActive ?? true,
            })),
          })),
        })));
        if (data.mapImageUrl) setBgImageUrl(data.mapImageUrl);
        if (typeof data.mapImageRotation === 'number') {
          setBgRotation(((data.mapImageRotation % 360) + 360) % 360);
        }
        setSelectedClientId(null);
        setDirty(true);
        toast.success('Đã nhập dữ liệu từ file JSON');
      } catch (err) {
        toast.error(err instanceof Error ? err.message : 'File JSON không hợp lệ!');
      }
    },
    [toast],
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
    if (previewMode) return;
    if (e.evt.button === 2) return;

    if (tool === 'draw') {
      const pos = getRelativePointer();
      if (pos) setTempPoints((pts) => [...pts, pos.x, pos.y]);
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
    const newScale = Math.max(ZOOM_MIN, Math.min(ZOOM_MAX, direction > 0 ? scale * 1.08 : scale / 1.08));
    setScale(newScale);
    setStagePos({
      x: pointer.x - mousePointTo.x * newScale,
      y: pointer.y - mousePointTo.y * newScale,
    });
  };

  const handleAnchorDragMove = (clientId: string, vertexIndex: number, node: Konva.Node) => {
    setZones((zs) =>
      zs.map((z) => {
        if (z.clientId !== clientId) return z;
        const points = [...z.points];
        points[vertexIndex * 2] = node.x();
        points[vertexIndex * 2 + 1] = node.y();
        return { ...z, points };
      }),
    );
  };

  const handleAnchorDragEnd = (clientId: string) => {
    anchorDragRef.current = null;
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
      if (isTypingTarget() || previewMode) return;

      if (e.code === 'Space') {
        spacePressedRef.current = true;
        return;
      }
      switch (e.code) {
        case 'KeyS':
          setTool('select');
          break;
        case 'KeyD':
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
          if (tool === 'draw') finishPolygon();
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
    cancelDrawing,
    finishPolygon,
    deleteZone,
  ]);

  useEffect(() => {
    const onBeforeUnload = (e: BeforeUnloadEvent) => {
      if (dirty) {
        e.preventDefault();
        e.returnValue = '';
      }
    };
    window.addEventListener('beforeunload', onBeforeUnload);
    return () => window.removeEventListener('beforeunload', onBeforeUnload);
  }, [dirty]);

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
        onNavigate={(item: OrganizerNavItem) => item === 'events' && navigate('/my-events')}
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

  const headerActions = (
    <div className="flex items-center gap-2">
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
        className="inline-flex items-center gap-1.5 rounded-lg border border-[#1f2937] px-3 py-2 text-xs font-bold text-[#9ca3af] transition hover:border-[#22c55e] hover:text-[#22c55e]"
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
        disabled={saving}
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

  return (
    <OrganizerLayout
      activeItem="events"
      title={
        <span className="block truncate text-sm font-bold text-white">
          Sơ đồ chỗ ngồi{eventTitle ? ` — ${eventTitle}` : ''}
          {dirty && <span className="ml-2 rounded bg-amber-500/15 px-1.5 py-0.5 text-[10px] font-bold text-amber-400">Chưa lưu</span>}
        </span>
      }
      headerActions={headerActions}
      onCreateEvent={() => undefined}
      onNavigate={(item) => item === 'events' && navigate('/my-events')}
      onNavigateAccount={() => navigate('/admin')}
      onLogout={() => navigate('/')}
    >
      <div className="flex min-h-[calc(100vh-64px)] flex-col bg-[#0c0f12]">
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
                  setTool(key);
                  if (key !== 'draw') cancelDrawing();
                }}
                title={`${label} (${hotkey})`}
                className={`inline-flex items-center gap-1.5 rounded-md px-3 py-1.5 text-xs font-bold transition ${
                  tool === key ? 'bg-[#22c55e] text-black' : 'text-[#9ca3af] hover:bg-[#2d323f] hover:text-white'
                }`}
              >
                <Icon className="h-3.5 w-3.5" /> {label}
              </button>
            ))}

            <span className="mx-2 h-5 w-px bg-[#1f2937]" />

            <button type="button" aria-label="Thu nhỏ" onClick={() => setScale((s) => Math.max(ZOOM_MIN, s / 1.2))}
              className="grid h-8 w-8 place-items-center rounded-md text-[#9ca3af] transition hover:bg-[#2d323f] hover:text-white">
              <ZoomOut className="h-4 w-4" />
            </button>
            <span className="min-w-[44px] text-center text-xs font-bold text-[#9ca3af]">{Math.round(scale * 100)}%</span>
            <button type="button" aria-label="Phóng to" onClick={() => setScale((s) => Math.min(ZOOM_MAX, s * 1.2))}
              className="grid h-8 w-8 place-items-center rounded-md text-[#9ca3af] transition hover:bg-[#2d323f] hover:text-white">
              <ZoomIn className="h-4 w-4" />
            </button>
            <button type="button" aria-label="Vừa khung" onClick={fitToScreen}
              className="grid h-8 w-8 place-items-center rounded-md text-[#9ca3af] transition hover:bg-[#2d323f] hover:text-white">
              <Maximize className="h-4 w-4" />
            </button>
            {bgImageObj && (
              <button type="button" aria-label={`Xoay ảnh nền (${bgRotation}° → ${(bgRotation + 90) % 360}°)`}
                onClick={rotateBackground} title={`Xoay ảnh nền 90° (hiện tại ${bgRotation}°)`}
                className="inline-flex h-8 items-center gap-1.5 rounded-md px-2.5 text-xs font-bold text-[#9ca3af] transition hover:bg-[#2d323f] hover:text-white">
                <RotateCw className="h-4 w-4" /> {bgRotation}°
              </button>
            )}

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
          <div className="flex-1 overflow-auto p-5">
            <PreviewPanel
              venueName={venueName}
              bgImageUrl={bgImageUrl}
              bgRotation={bgRotation}
              zones={zones}
              onExit={() => setPreviewMode(false)}
            />
          </div>
        ) : (
          <div className="flex flex-1 flex-col overflow-hidden lg:flex-row">
            {/* Canvas */}
            <div
              ref={containerRef}
              className={`relative min-h-[420px] flex-1 ${tool === 'pan' ? 'cursor-grab' : tool === 'draw' ? 'cursor-crosshair' : tool === 'addSeat' ? 'cursor-cell' : ''}`}
              style={{ backgroundColor: '#14181f' }}
            >
              <Stage
                ref={stageRef}
                width={containerSize.width}
                height={containerSize.height}
                scaleX={scale}
                scaleY={scale}
                x={stagePos.x}
                y={stagePos.y}
                draggable={tool === 'pan'}
                onDragEnd={(e) => e.target === e.currentTarget && setStagePos({ x: e.target.x(), y: e.target.y() })}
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
                      <Line points={[0, 24, canvasSize.width, 24]} stroke="#1f2937" strokeWidth={1} />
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
                          if (tool === 'select') e.target.getStage()?.container().style.setProperty('cursor', 'pointer');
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
                        draggable
                        hitStrokeWidth={12}
                        onMouseDown={() => {
                          anchorDragRef.current = { clientId: selectedZone.clientId, vertexIndex: i };
                        }}
                        onDragMove={(e) => handleAnchorDragMove(selectedZone.clientId, i, e.target)}
                        onDragEnd={() => handleAnchorDragEnd(anchorDragRef.current?.clientId ?? selectedZone.clientId)}
                      />
                    ))}
                </Layer>

                {/* Seat grid — lưới ghế theo cấu hình hàng × số lượng. Chọn zone
                    (chế độ Chọn) để click bật/tắt từng ghế; dùng "Thêm ghế" để
                    đặt ghế ngoài lưới vào hàng gần nhất. */}
                <Layer>
                  {zones.flatMap((zone) => {
                    if (zone.type !== 1) return [];
                    const interactive =
                      zone.clientId === selectedClientId && tool === 'select' && !previewMode;
                    return displaySeatRows(zone).flatMap((row) =>
                      row.seats.map((seat) => (
                        <Circle
                          key={`${zone.clientId}:${row.label}:${seat.n}`}
                          x={seat.x}
                          y={seat.y}
                          radius={3.4}
                          fill={seat.active ? '#e5e7eb' : '#374151'}
                          stroke={interactive && seat.active ? zone.color : undefined}
                          strokeWidth={1}
                          opacity={
                            selectedClientId === null || zone.clientId === selectedClientId ? 0.95 : 0.55
                          }
                          listening={interactive}
                          // Vùng bắt sự kiện click rộng hơn bán kính hiển thị rất nhiều
                          // (hitStrokeWidth ~ 12px màn hình bất kể zoom) — ghế nhỏ vẫn
                          // bấm trúng dễ dàng ở mức zoom thấp (xem C.3).
                          hitStrokeWidth={12}
                          onClick={(e) => {
                            e.cancelBubble = true;
                            toggleSeat(zone.clientId, row.label, seat.n);
                          }}
                          onTap={(e) => {
                            e.cancelBubble = true;
                            toggleSeat(zone.clientId, row.label, seat.n);
                          }}
                        />
                      )),
                    );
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
            <aside className="w-full shrink-0 overflow-y-auto border-l border-[#1f2937] bg-[#111419] p-4 lg:w-[320px]">
              <BackgroundCard
                bgImageUrl={bgImageUrl}
                uploading={uploadingBg}
                bgRotation={bgRotation}
                onRotate={rotateBackground}
                onPick={() => fileInputRef.current?.click()}
                onRemove={() => {
                  setBgImageUrl(undefined);
                  setBgRotation(0);
                  setDirty(true);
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

              <ZoneFormCard
                zone={selectedZone}
                onPatch={patchSelectedZone}
                onAddRow={addRow}
                onPatchRow={patchRow}
                onRemoveRow={removeRow}
                onDelete={() => selectedZone && deleteZone(selectedZone.clientId)}
                tickets={eventTickets}
                effectiveSectionOf={effectiveSectionOf}
                onRelinkTicket={relinkTicket}
                addSeatActive={tool === 'addSeat'}
                onToggleAddSeat={() => setTool((t) => (t === 'addSeat' ? 'select' : 'addSeat'))}
              />

              <ZoneListCard
                zones={zones}
                selectedClientId={selectedClientId}
                onSelect={setSelectedClientId}
                onFocus={(zone) => {
                  setSelectedClientId(zone.clientId);
                  focusOnPolygon(stageRef.current, zone.points, containerSize);
                }}
                onDelete={deleteZone}
              />

              <p className="mt-4 rounded-lg border border-accent/20 bg-accent/5 px-3 py-2.5 text-[11px] leading-relaxed text-[#9ca3af]">
                Sau khi lưu, dùng ID khu vực làm <strong className="text-white">Seat map section</strong> khi
                tạo hạng vé Reserved Seating. Khách hàng sẽ thấy đúng sơ đồ này ở trang sự kiện.
              </p>
            </aside>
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
  bgImageUrl,
  uploading,
  bgRotation,
  onRotate,
  onPick,
  onRemove,
}: {
  bgImageUrl?: string;
  uploading: boolean;
  bgRotation?: number;
  onRotate?: () => void;
  onPick: () => void;
  onRemove: () => void;
}) {
  const resolved = resolveMapImageUrl(bgImageUrl);
  return (
    <section className="mb-4">
      <h2 className="mb-2 text-[11px] font-black uppercase tracking-wider text-[#6b7280]">Ảnh mặt bằng</h2>
      {resolved ? (
        <div className="overflow-hidden rounded-xl border border-[#1f2937] bg-[#1c212b]">
          <img src={resolved} alt="Ảnh mặt bằng" className="h-28 w-full object-cover" />
          <div className="flex items-center justify-between px-3 py-2">
            <button
              type="button"
              onClick={onPick}
              className="inline-flex items-center gap-1 text-[11px] font-bold text-[#9ca3af] transition hover:text-[#22c55e]"
            >
              <ImagePlus className="h-3.5 w-3.5" /> Đổi ảnh
            </button>
            <button
              type="button"
              onClick={onRemove}
              className="inline-flex items-center gap-1 text-[11px] font-bold text-red-400 transition hover:text-red-300"
            >
              <Trash2 className="h-3.5 w-3.5" /> Gỡ ảnh
            </button>
          </div>
          <div className="border-t border-[#1f2937] px-3 py-2">
            <button
              type="button"
              onClick={onRotate}
              title="Xoay ảnh nền 90° theo chiều kim đồng hồ — các khu vực vẽ sẵn xoay theo ảnh"
              className="flex w-full items-center justify-between text-[11px] font-bold text-[#9ca3af] transition hover:text-white"
            >
              <span className="inline-flex items-center gap-1">
                <RotateCw className="h-3.5 w-3.5" /> Xoay ảnh nền
              </span>
              <span className="rounded bg-[#262c38] px-1.5 py-0.5 text-[10px] tabular-nums">{bgRotation ?? 0}°</span>
            </button>
          </div>
        </div>
      ) : (
        <button
          type="button"
          onClick={onPick}
          disabled={uploading}
          className="flex w-full flex-col items-center justify-center gap-2 rounded-xl border border-dashed border-[#1f2937] bg-[#1c212b] px-4 py-8 text-center transition hover:border-[#22c55e]/50"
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
  onRelinkTicket,
  addSeatActive = false,
  onToggleAddSeat,
}: {
  zone: EditorZone | null;
  onPatch: (patch: Partial<EditorZone>) => void;
  onAddRow: () => void;
  onPatchRow: (index: number, patch: Partial<EditorZone['rows'][number]>) => void;
  onRemoveRow: (index: number) => void;
  onDelete: () => void;
  /** Hạng vé sự kiện (đã áp pending relinks ở parent) — nguồn liên kết khu vực */
  tickets?: EventTicketLink[];
  effectiveSectionOf?: (ticket: EventTicketLink) => string | undefined;
  onRelinkTicket?: (ticketId: string, sectionId: string | undefined) => void;
  addSeatActive?: boolean;
  onToggleAddSeat?: () => void;
}) {
  if (!zone) {
    return (
      <section className="mb-4 rounded-xl border border-dashed border-[#1f2937] bg-[#1c212b] px-4 py-6 text-center">
        <p className="text-xs text-[#6b7280]">
          Chọn một khu vực trên canvas hoặc bấm <strong className="text-[#9ca3af]">D</strong> để vẽ khu vực mới.
        </p>
      </section>
    );
  }

  // ===== Liên kết khu vực ↔ hạng vé + auto-validate capacity =====
  const linkedTickets = tickets.filter((t) => effectiveSectionOf?.(t) === zone.id);
  const availableTickets = tickets.filter((t) => effectiveSectionOf?.(t) !== zone.id);
  const linkedCapacity = linkedTickets.reduce((sum, t) => sum + t.capacity, 0);
  const zoneCap = zone.type === 0 ? Math.max(0, Math.floor(zone.gaCapacity || 0)) : zoneSeatCapacity(zone);
  const overBy = linkedCapacity - zoneCap;
  /** Số chỗ còn dư chưa gắn hạng vé nào — không bán được, cảnh báo mềm (không chặn). */
  const unassigned = Math.max(0, zoneCap - linkedCapacity);

  /**
   * Chặn giảm seatCount khi hàng đang có layout tay (row.seats) và số ghế active
   * lớn hơn giá trị mới — cảnh báo để organizer không mất layout tay vô tình.
   */
  const patchRowWithWarning = (index: number, patch: Partial<EditorZone['rows'][number]>) => {
    const row = zone.rows[index];
    const nextSeatCount = patch.seatCount;
    const isReducing =
      typeof nextSeatCount === 'number' &&
      row?.seats &&
      row.seats.filter((s) => s.active).length > nextSeatCount;
    if (isReducing && row.seats) {
      const lost = row.seats
        .filter((s) => s.active)
        .slice(nextSeatCount as number)
        .map((s) => s.n);
      const ok = window.confirm(
        `Giảm số ghế của hàng "${row.label}" xuống ${nextSeatCount} sẽ tắt/xóa ${lost.length} ghế đang bật: ` +
          `${lost.join(', ')}. Layout tay của các ghế này sẽ bị mất khi lưu. Tiếp tục?`,
      );
      if (!ok) return;
    }
    onPatchRow(index, patch);
  };

  return (
    <section className="mb-4 rounded-xl border border-[#1f2937] bg-[#1c212b] p-4">
      <div className="mb-3 flex items-center justify-between">
        <h2 className="text-[11px] font-black uppercase tracking-wider text-[#6b7280]">Thuộc tính khu vực</h2>
        <button
          type="button"
          onClick={onDelete}
          className="grid h-7 w-7 place-items-center rounded-md text-red-400 transition hover:bg-red-500/10"
          aria-label="Xóa khu vực"
        >
          <Trash2 className="h-3.5 w-3.5" />
        </button>
      </div>

      <label className="mb-1 block text-[10px] font-bold uppercase text-[#6b7280]">Tên</label>
      <input
        value={zone.name}
        onChange={(e) => onPatch({ name: e.target.value })}
        className="mb-3 w-full rounded-lg border border-[#1f2937] bg-[#14181f] px-3 py-2 text-xs text-white outline-none transition focus:border-[#22c55e]"
      />

      <label className="mb-1 block text-[10px] font-bold uppercase text-[#6b7280]">Loại</label>
      <div className="mb-3 grid grid-cols-2 gap-2">
        {([
          { value: 1, label: 'Ghế cố định' },
          { value: 0, label: 'Tự do (GA)' },
        ] as const).map(({ value, label }) => (
          <button
            key={value}
            type="button"
            onClick={() => onPatch({ type: value })}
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

      {zone.type === 0 ? (
        <>
          <label className="mb-1 block text-[10px] font-bold uppercase text-[#6b7280]">Sức chứa (GA)</label>
          <input
            type="number"
            min={0}
            value={zone.gaCapacity}
            onChange={(e) => onPatch({ gaCapacity: Math.max(0, Number(e.target.value) || 0) })}
            className="w-full rounded-lg border border-[#1f2937] bg-[#14181f] px-3 py-2 text-xs text-white outline-none transition focus:border-[#22c55e]"
          />
        </>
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
              <div key={index} className="flex items-center gap-2">
                <input
                  value={row.label}
                  onChange={(e) => onPatchRow(index, { label: e.target.value })}
                  placeholder="Hàng"
                  className="w-16 shrink-0 rounded-lg border border-[#1f2937] bg-[#14181f] px-2 py-1.5 text-xs text-white outline-none focus:border-[#22c55e]"
                />
                <input
                  type="number"
                  min={0}
                  max={200}
                  value={row.seatCount}
                  onChange={(e) => patchRowWithWarning(index, { seatCount: Math.max(0, Math.min(200, Number(e.target.value) || 0)) })}
                  className="w-full rounded-lg border border-[#1f2937] bg-[#14181f] px-2 py-1.5 text-xs text-white outline-none focus:border-[#22c55e]"
                />
                <button
                  type="button"
                  onClick={() => onRemoveRow(index)}
                  aria-label={`Xóa hàng ${row.label}`}
                  className="shrink-0 text-[#6b7280] transition hover:text-red-400"
                >
                  <Trash2 className="h-3.5 w-3.5" />
                </button>
              </div>
            ))}
          </div>

          {/* Cảnh báo hình dạng: lưới sinh theo polygon thực (point-in-polygon) có thể
              đặt ít ghế hơn seatCount — hướng organizer sang thêm ghế bằng tay. */}
          {zone.points.length >= 6 && (() => {
            const fit = countSeatsInsidePolygon(zone.points, zone.rows);
            const shortfalls = fit.filter((f) => f.actual < f.expected);
            if (shortfalls.length === 0) return null;
            return (
              <p className="mt-2 rounded-lg border border-amber-500/25 bg-amber-500/10 px-2.5 py-2 text-[10px] leading-relaxed text-amber-300">
                ⚠ Hình dạng khu vực chỉ đặt được{' '}
                {shortfalls.map((f) => `${f.label}: ${f.actual}/${f.expected}`).join(', ')} ghế.
                Phần còn lại cần dùng &quot;Thêm ghế&quot; để đặt bằng tay.
              </p>
            );
          })()}
        </>
      )}

      {/* ===== Ghế lẻ: thêm ngoài lưới / tắt-bật bằng click trên canvas ===== */}
      {zone.type === 1 && (
        <div className="mt-3 rounded-lg border border-[#1f2937] bg-[#14181f] p-2.5">
          <div className="flex items-center justify-between gap-2">
            <span className="text-[10px] font-bold uppercase tracking-wider text-[#6b7280]">Ghế lẻ</span>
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
            Click lên ghế để <strong className="text-[#9ca3af]">tắt/bật</strong> (ghế xám = ngừng bán).
            &quot;Thêm ghế&quot; đặt ghế mới tại điểm click, vào hàng gần nhất.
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
                      onClick={() => onRelinkTicket(ticket.id, undefined)}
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

          {availableTickets.length > 0 && onRelinkTicket && (
            <select
              value=""
              onChange={(e) => {
                if (e.target.value) onRelinkTicket(e.target.value, zone.id ?? undefined);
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

          <p
            className={`mt-1.5 text-[10px] font-bold ${
              overBy > 0
                ? 'text-red-400'
                : linkedCapacity > 0 && unassigned === 0
                  ? 'text-emerald-400'
                  : 'text-amber-400'
            }`}
          >
            {overBy > 0
              ? `⚠ Vượt ${overBy.toLocaleString('vi-VN')} chỗ — giảm capacity hạng vé hoặc thêm ghế/hàng rồi lưu lại`
              : linkedCapacity === 0
                ? `Sức chứa ${zoneCap.toLocaleString('vi-VN')} · chưa gắn hạng vé nào — khu vực sẽ không bán được`
                : unassigned > 0
                  ? `ℹ️ Còn ${unassigned.toLocaleString('vi-VN')} chỗ chưa gắn hạng vé — sẽ không bán được`
                  : `Sức chứa ${zoneCap.toLocaleString('vi-VN')} · hạng vé cần ${linkedCapacity.toLocaleString('vi-VN')} ✓`}
          </p>

          {/* C.5 — validate mềm khuyến nghị 1 khu vực : 1 hạng vé (không chặn) */}
          {linkedTickets.length > 2 && (
            <p className="mt-1.5 rounded-md border border-sky-500/20 bg-sky-500/5 px-2 py-1.5 text-[10px] leading-relaxed text-sky-300">
              💡 Khuyến nghị: khu vực này đang gắn {linkedTickets.length} hạng vé. Nên cấu hình
              1 khu vực tương ứng 1 hạng vé để dễ quản lý và hiển thị rõ ràng cho khách hàng.
            </p>
          )}
        </div>
      )}

      <label className="mb-1 mt-3 block text-[10px] font-bold uppercase text-[#6b7280]">Màu</label>
      <div className="flex items-center gap-2">
        <div className="flex gap-1.5">
          {PRESET_COLORS.map((color) => (
            <button
              key={color}
              type="button"
              aria-label={`Chọn màu ${color}`}
              onClick={() => onPatch({ color })}
              className={`h-6 w-6 rounded-full border-2 transition ${
                zone.color.toLowerCase() === color.toLowerCase() ? 'border-white' : 'border-transparent'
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
  bgImageUrl,
  bgRotation,
  zones,
  onExit,
}: {
  venueName: string;
  bgImageUrl?: string;
  bgRotation: number;
  zones: EditorZone[];
  onExit: () => void;
}) {
  const previewMap = useMemo(
    () => ({
      venueId: 'preview',
      mapImageUrl: bgImageUrl,
      mapImageRotation: bgRotation,
      sections: zones.map((z) => ({
        id: z.id ?? z.clientId,
        name: z.name,
        type: z.type,
        points: z.points,
        color: z.color,
        gaCapacity: z.gaCapacity,
        seatCount: zoneSeatCapacity(z),
        rows: z.rows.map((r, i) => ({ id: r.id ?? `row-${i}`, rowLabel: r.label, displayOrder: i, seatCount: r.seatCount })),
      })),
    }),
    [bgImageUrl, bgRotation, zones],
  );

  return (
    <div className="mx-auto max-w-4xl">
      <div className="mb-3 flex items-center justify-between">
        <p className="text-xs text-[#9ca3af]">
          Xem trước góc nhìn khách hàng{venueName ? ` — ${venueName}` : ''}
        </p>
        <button
          type="button"
          onClick={onExit}
          className="rounded-lg border border-[#1f2937] px-3 py-1.5 text-xs font-bold text-[#9ca3af] transition hover:text-white"
        >
          Thoát xem trước
        </button>
      </div>
      <VenueSeatingMapView map={previewMap} ticketsBySection={{}} height={480} />
    </div>
  );
}

// ============================================================
// Utils
// ============================================================

function hexToRgba(hex: string, alpha = 0.4): string {
  let value = hex.replace('#', '');
  if (value.length === 3) {
    value = value.split('').map((c) => c + c).join('');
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
  containerSize: { width: number; height: number },
) {
  if (!stage || points.length < 2) return;
  const bbox = polygonBBox(points);
  const centerX = (bbox.minX + bbox.maxX) / 2;
  const centerY = (bbox.minY + bbox.maxY) / 2;
  const s = stage.scaleX();
  stage.position({
    x: containerSize.width / 2 - centerX * s,
    y: containerSize.height / 2 - centerY * s,
  });
  stage.batchDraw();
}
