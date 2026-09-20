import { useCallback, useEffect, useState } from 'react';
import {
  CheckCircle,
  Loader2,
} from 'lucide-react';
import { useNavigate, useParams } from 'react-router-dom';
import { useAuth } from '../shared/auth';
import { catalogApi, uploadMediaFile } from '../shared/catalogApi';
import { mapApi, type MapSectionDto } from '../shared/mapApi';
import OrganizerLayout from '../organizer/OrganizerLayout';
import type { OrganizerNavItem } from '../organizer/OrganizerLayout';
import { mediaUrl } from '../catalog/catalogUtils';
import { useToast } from '../components/ui/Toast';
import { LoadingState } from '../components/ui/LoadingState';
import StepBasicInfo, { type BasicInfoData } from './StepBasicInfo';
import StepSchedule, { type ShowData, type TicketTypeData } from './StepSchedule';
import StepSettings, { type SettingsData } from './StepVenue';
import StepReview, { type BankInfoData } from './StepReview';

const STEPS = [
  { label: 'Thông tin sự kiện', short: '1' },
  { label: 'Thời gian & Loại vé', short: '2' },
  { label: 'Cài đặt', short: '3' },
  { label: 'Thông tin thanh toán', short: '4' },
];

/** Convert ISO string → yyyy-MM-ddTHH:mm (local datetime-local value) */
function toDatetimeLocal(iso: string): string {
  if (!iso) return '';
  const d = new Date(iso);
  if (Number.isNaN(d.getTime())) return iso;
  const pad = (n: number) => String(n).padStart(2, '0');
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${pad(d.getHours())}:${pad(d.getMinutes())}`;
}

/**
 * CreateEventPage — supports both /create and /edit/:id routes.
 * Uses react-router: navigate, useParams for editingEventId.
 */
export default function CreateEventPage() {
  const { id } = useParams<{ id: string }>();
  const editingEventId = id ?? undefined;
  const navigate = useNavigate();
  const { isAuthenticated, login, logout: authLogout } = useAuth();
  const toast = useToast();

  // ── Navigation callbacks (stable refs) ──
  const onClose = useCallback(() => navigate('/my-events'), [navigate]);
  // When submit succeeds we show the success screen (createdId state) and let
  // the user choose where to go next — so no navigate here.
  const onCreated = useCallback((_eventId: string) => undefined, []);
  const onNavigateAccount = () => navigate('/admin');
  const onLogout = () => { void authLogout().then(() => navigate('/')); };

  // Modals and UI States
  const [showPolicyModal, setShowPolicyModal] = useState(true);
  const [step, setStep] = useState(0);
  const [submitting, setSubmitting] = useState(false);
  const [loadingEvent, setLoadingEvent] = useState(!!editingEventId);
  const [uploadingType, setUploadingType] = useState<'pc' | 'mobile' | 'logo' | null>(null);
  const [uploadingTicket, setUploadingTicket] = useState(false);
  const [submitError, setSubmitError] = useState<string | null>(null);
  const [savingDraft, setSavingDraft] = useState(false);
  const [createdId, setCreatedId] = useState<string | null>(null);
  /**
   * VenueId hiện có của sự kiện đang sửa (hoặc venue vừa tạo trong phiên).
   * BẮT BUỘC tái dùng khi lưu: sơ đồ ghế (map_sections) gắn theo CatalogVenueId,
   * nếu tạo venue mới mỗi lần submit thì event sẽ trỏ sang venue trắng và
   * mất sơ đồ đã thiết lập ở trang Map Editor.
   */
  const [existingVenueId, setExistingVenueId] = useState<string | undefined>(undefined);
  /** Khu vực sơ đồ ghế của venue — để gắn hạng vé với khu vực ở Step 2. */
  const [mapSections, setMapSections] = useState<MapSectionDto[]>([]);

  // Step data
  const [basic, setBasic] = useState<BasicInfoData>({
    title: '',
    category: '',
    description: '',
    mode: 'Offline',
    venueName: '',
    province: '',
    district: '',
    ward: '',
    addressDetail: '',
    organizerName: '',
    organizerInfo: '',
  });
  const [shows, setShows] = useState<ShowData[]>([]);
  const [settings, setSettings] = useState<SettingsData>({
    deliveryMode: 'E-Ticket',
    refundPolicy: 'No-Refund',
    supportContactName: '',
    supportContactPhone: '',
    seoKeywords: '',
  });
  const [bank, setBank] = useState<BankInfoData>({
    bankName: '',
    accountNumber: '',
    accountHolder: '',
    bankBranch: '',
  });

  // ── Edit mode: fetch event detail & pre-fill toàn bộ form ──
  useEffect(() => {
    if (!editingEventId) return;
    let cancelled = false;

    const load = async () => {
      setLoadingEvent(true);
      setSubmitError(null);
      try {
        const dto = await catalogApi.getMyEvent(editingEventId);

        // Venue chi tiết (nếu có)
        let venue: Awaited<ReturnType<typeof catalogApi.getVenue>> | undefined;
        if (dto.venueId) {
          try {
            venue = await catalogApi.getVenue(dto.venueId.toString());
          } catch {
            venue = undefined;
          }
        }

        if (cancelled) return;

        // Ghi nhớ venue hiện có để các lần Lưu/Gửi duyệt sau TÁI SỬ DỤNG
        // thay vì tạo venue mới (nguyên nhân làm mất sơ đồ ghế).
        setExistingVenueId(dto.venueId?.toString());

        // ── Step 1: Basic info ──
        setBasic({
          title: dto.title ?? '',
          category: dto.categorySlugs?.[0] ?? dto.categorySlug ?? '',
          description: dto.description ?? '',
          mode: dto.mode === 1 ? 'Online' : 'Offline',
          venueName: venue?.name ?? '',
          province: venue?.province ?? '',
          district: venue?.district ?? '',
          ward: venue?.ward ?? '',
          addressDetail: venue?.addressDetail ?? '',
          organizerName: dto.organizerName ?? '',
          organizerInfo: dto.organizerInfo ?? '',
          bannerPcMediaId: dto.bannerMediaId ?? undefined,
          bannerPcPreview: mediaUrl(dto.bannerMediaId),
          bannerMobileMediaId: dto.bannerMobileMediaId ?? undefined,
          bannerMobilePreview: mediaUrl(dto.bannerMobileMediaId),
          organizerLogoMediaId: dto.organizerLogoMediaId ?? undefined,
          organizerLogoPreview: mediaUrl(dto.organizerLogoMediaId),
        });

        // ── Step 2: Shows & Ticket types ──
        const showsData: ShowData[] = (dto.shows ?? []).map((show, si) => ({
          id: `show-${si}-${show.id}`,
          startAt: toDatetimeLocal(show.startAt),
          endAt: toDatetimeLocal(show.endAt),
          ticketTypes: (show.ticketTypes ?? []).map((ticket, ti) => ({
            id: `ticket-${si}-${ti}-${ticket.id}`,
            name: ticket.name,
            price: Number(ticket.price) || 0,
            capacity: ticket.capacity,
            minPerOrder: ticket.minPerOrder,
            maxPerOrder: ticket.maxPerOrder,
            saleStartAt: toDatetimeLocal(ticket.saleStartAt),
            saleEndAt: toDatetimeLocal(ticket.saleEndAt),
            description: ticket.description ?? '',
            image: ticket.imageMediaId ?? '',
            seatMapSectionId: ticket.seatMapSectionId ?? undefined,
          })) as TicketTypeData[],
        }));
        setShows(showsData);

        // Khu vực sơ đồ ghế của venue (best-effort) cho dropdown gắn hạng vé
        try {
          const map = dto.venueId ? await mapApi.getVenueMap(dto.venueId.toString()) : null;
          if (!cancelled) setMapSections(map?.sections ?? []);
        } catch {
          if (!cancelled) setMapSections([]);
        }

        // ── Step 3: Settings ──
        setSettings({
          deliveryMode: (dto.deliveryMode === 'Paper-Ticket' ? 'Paper-Ticket' : 'E-Ticket') as 'E-Ticket' | 'Paper-Ticket',
          refundPolicy: (dto.refundPolicy === 'Refundable' ? 'Refundable' : 'No-Refund') as 'No-Refund' | 'Refundable',
          supportContactName: dto.supportContactName ?? '',
          supportContactPhone: dto.supportContactPhone ?? '',
          seoKeywords: dto.seoKeywords ?? '',
        });

        // ── Step 4: Bank info ──
        setBank({
          bankName: dto.bankName ?? '',
          accountNumber: dto.bankAccountNumber ?? '',
          accountHolder: dto.bankAccountHolder ?? '',
          bankBranch: dto.bankBranch ?? '',
        });
      } catch (err) {
        if (!cancelled) {
          setSubmitError(err instanceof Error ? err.message : 'Không thể tải thông tin sự kiện');
        }
      } finally {
        if (!cancelled) setLoadingEvent(false);
      }
    };

    void load();
    return () => {
      cancelled = true;
    };
  }, [editingEventId]);

  // Validation (relaxed — allow "Lưu" at any point, "Tiếp tục" requires minimum)
  const canContinue = useCallback(() => {
    if (step === 0) {
      return basic.title.trim().length >= 3;
    }
    if (step === 1) {
      if (shows.length === 0) return false;
      return shows.every((s) => !!s.startAt && !!s.endAt && s.startAt < s.endAt);
    }
    return true;
  }, [step, basic, shows]);

  const nextStep = () => setStep((s) => Math.min(s + 1, STEPS.length - 1));
  const prevStep = () => setStep((s) => Math.max(s - 1, 0));

  // Upload handler
  const handleUpload = useCallback(
    async (file: File, type: 'pc' | 'mobile' | 'logo') => {
      if (!isAuthenticated) { login(); return; }
      setUploadingType(type);
      try {
        const preview = URL.createObjectURL(file);
        const asset = await uploadMediaFile(file, 'Catalog');
        if (type === 'pc') setBasic((s) => ({ ...s, bannerPcPreview: preview, bannerPcMediaId: asset.id }));
        else if (type === 'mobile') setBasic((s) => ({ ...s, bannerMobilePreview: preview, bannerMobileMediaId: asset.id }));
        else if (type === 'logo') setBasic((s) => ({ ...s, organizerLogoPreview: preview, organizerLogoMediaId: asset.id }));
      } catch (err) {
        alert(err instanceof Error ? err.message : 'Tải ảnh thất bại');
      } finally {
        setUploadingType(null);
      }
    },
    [isAuthenticated, login]
  );

  /** Upload hình ảnh vé — trả về mediaId để gắn vào ticket */
  const handleUploadTicketImage = useCallback(
    async (file: File): Promise<string> => {
      if (!isAuthenticated) { login(); throw new Error('Vui lòng đăng nhập'); }
      setUploadingTicket(true);
      try {
        const asset = await uploadMediaFile(file, 'Catalog');
        return asset.id;
      } catch (err) {
        throw err instanceof Error ? err : new Error('Tải ảnh vé thất bại');
      } finally {
        setUploadingTicket(false);
      }
    },
    [isAuthenticated, login]
  );

  // Submit / Save (Lưu = save draft, Gửi duyệt = save + submit)
  const saveEvent = useCallback(
    async (submit: boolean) => {
      if (!isAuthenticated) { login(); return; }
      if (submit) {
        setSubmitting(true);
      } else {
        setSavingDraft(true);
      }
      setSubmitError(null);
      try {
        let venueId: string | undefined;
        if (basic.mode === 'Offline' && basic.venueName.trim()) {
          const venuePayload = {
            name: basic.venueName.trim(),
            province: basic.province || undefined,
            district: basic.district || undefined,
            ward: basic.ward || undefined,
            addressDetail: basic.addressDetail || undefined,
          };
          if (existingVenueId) {
            // Sự kiện đã có venue → CẬP NHẬT venue đó, giữ nguyên venueId
            // để sơ đồ ghế theo CatalogVenueId không bị "mất".
            const updated = await catalogApi.updateVenue(existingVenueId, venuePayload);
            venueId = updated.id;
          } else {
            const createdVenue = await catalogApi.createVenue(venuePayload);
            venueId = createdVenue.id;
            setExistingVenueId(createdVenue.id);
          }
        } else if (basic.mode !== 'Offline') {
          setExistingVenueId(undefined);
        }

        const startTimes = shows.map((s) => new Date(s.startAt).getTime()).filter(Boolean);
        const endTimes = shows.map((s) => new Date(s.endAt).getTime()).filter(Boolean);
        const minStart = startTimes.length > 0 ? new Date(Math.min(...startTimes)).toISOString() : new Date().toISOString();
        const maxEnd = endTimes.length > 0 ? new Date(Math.max(...endTimes)).toISOString() : new Date(Date.now() + 86400000).toISOString();

        const payload = {
          title: basic.title.trim(),
          description: basic.description.trim() || undefined,
          categorySlugs: basic.category ? [basic.category] : [],
          // Backend serializes EventMode as number: 0 = Offline, 1 = Online
          mode: (basic.mode === 'Online' ? 1 : 0) as 0 | 1,
          venueId,
          bannerMediaId: basic.bannerPcMediaId,
          bannerMobileMediaId: basic.bannerMobileMediaId,
          deliveryMode: settings.deliveryMode,
          refundPolicy: settings.refundPolicy,
          supportContactName: settings.supportContactName.trim() || undefined,
          supportContactPhone: settings.supportContactPhone.trim() || undefined,
          seoKeywords: settings.seoKeywords.trim() || undefined,
          bankName: bank.bankName.trim() || undefined,
          bankAccountNumber: bank.accountNumber.trim() || undefined,
          bankAccountHolder: bank.accountHolder.trim() || undefined,
          bankBranch: bank.bankBranch.trim() || undefined,
          organizerName: basic.organizerName.trim() || undefined,
          organizerInfo: basic.organizerInfo.trim() || undefined,
          organizerLogoMediaId: basic.organizerLogoMediaId,
          startAt: minStart,
          endAt: maxEnd,
        };

        const event = editingEventId
          ? await catalogApi.updateEvent(editingEventId, payload)
          : await catalogApi.createEvent(payload);

        // Nếu đang edit, tránh tạo trùng show/ticket — chỉ thêm khi event vừa tạo mới.
        // (Backend UpdateEvent chưa có endpoint thay thế shows; xem note cuối file.)
        if (!editingEventId) {
          for (const show of shows) {
            const createdShow = await catalogApi.createShow(event.id, {
              startAt: new Date(show.startAt).toISOString(),
              endAt: new Date(show.endAt).toISOString(),
            });
            for (const ticket of show.ticketTypes) {
              await catalogApi.createTicketType(createdShow.id, {
                seatMapSectionId: ticket.seatMapSectionId || undefined,
                name: ticket.name,
                price: ticket.price,
                capacity: ticket.capacity,
                minPerOrder: ticket.minPerOrder,
                maxPerOrder: ticket.maxPerOrder,
                description: ticket.description?.trim() || undefined,
                imageMediaId: ticket.image || undefined,
                saleStartAt: new Date(ticket.saleStartAt).toISOString(),
                saleEndAt: new Date(ticket.saleEndAt).toISOString(),
              });
            }
          }
        }

        if (submit) {
          try {
            await catalogApi.submitEvent(event.id);
            toast.success('Sự kiện đã được gửi đi duyệt');
          } catch {
            toast.info('Sự kiện đã được lưu nhưng gửi duyệt thất bại. Bạn có thể gửi lại sau.');
          }
          setCreatedId(event.id);
          onCreated(event.id);
        } else {
          toast.success('Đã lưu nháp thành công');
        }
      } catch (err) {
        const msg = err instanceof Error ? err.message : (editingEventId ? 'Cập nhật sự kiện thất bại. Vui lòng thử lại.' : 'Tạo sự kiện thất bại. Vui lòng thử lại.');
        setSubmitError(msg);
        toast.error(msg);
      } finally {
        setSubmitting(false);
        setSavingDraft(false);
      }
    },
    [isAuthenticated, login, basic, shows, settings, bank, editingEventId, existingVenueId]
  );

  const handleSubmit = useCallback(() => saveEvent(true), [saveEvent]);
  const handleSaveDraft = useCallback(() => saveEvent(false), [saveEvent]);

  // ── Loading (edit mode: đang fetch event) ────────────────────────────────
  if (loadingEvent) {
    return (
      <div className="flex h-screen items-center justify-center bg-[#111419] text-white">
        <LoadingState label="Đang tải thông tin sự kiện..." />
      </div>
    );
  }

  // ── Policy Modal ──────────────────────────────────────────────────────────
  if (showPolicyModal) {
    return (
      <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/80 px-4 backdrop-blur-sm">
        <div className="w-full max-w-xl overflow-hidden rounded-2xl bg-white shadow-2xl">
          <div className="bg-[#f8fafc] px-6 py-5 border-b border-[#e2e8f0]">
            <h2 className="text-sm font-black text-[#0f172a] uppercase tracking-widest">
              LƯU Ý KHI ĐĂNG TẢI SỰ KIỆN
            </h2>
          </div>
          <div className="p-6 space-y-4 text-xs leading-relaxed text-[#334155]">
            <p>
              1. Vui lòng <strong className="text-black">không hiển thị thông tin liên lạc của Ban Tổ Chức</strong> (ví dụ: Số điện thoại/ Email/ Website/ Facebook/ Instagram...) <strong className="text-black">trên banner và trong nội dung bài đăng</strong>. Chỉ sử dụng duy nhất Hotline Ticketbox – 1900.6408.
            </p>
            <p>
              2. Trong trường hợp Ban tổ chức tạo mới hoặc cập nhật sự kiện không đúng theo quy định nêu trên, Ticketbox <strong className="text-[#e11d48]">có quyền từ chối phê duyệt sự kiện</strong>.
            </p>
            <p>
              3. Ticketbox sẽ liên tục kiểm tra thông tin các sự kiện đang được hiển thị trên nền tảng, nếu phát hiện có sai phạm liên quan đến hình ảnh/ nội dung bài đăng, Ticketbox <strong className="text-[#e11d48]">có quyền gỡ bỏ hoặc từ chối cung cấp dịch vụ</strong> đối với các sự kiện này, dựa theo điều khoản 2.9 trong Hợp đồng dịch vụ.
            </p>
          </div>
          <div className="flex justify-center border-t border-[#e2e8f0] px-6 py-4 bg-[#f8fafc]">
            <button
              type="button"
              onClick={() => setShowPolicyModal(false)}
              className="rounded-lg bg-[#00b156] hover:bg-[#009647] px-10 py-2 text-xs font-bold text-white transition"
            >
              OK
            </button>
          </div>
        </div>
      </div>
    );
  }

  // ── Success Screen ────────────────────────────────────────────────────────
  if (createdId) {
    return (
      <div className="flex min-h-screen bg-[#0c0f12] items-center justify-center px-4 text-center">
        <div className="max-w-md w-full p-8 rounded-2xl bg-[#14181f] border border-[#1f2937] flex flex-col items-center">
          <div className="mb-6 grid h-20 w-20 place-items-center rounded-full bg-[#00b156]/20">
            <CheckCircle className="h-10 w-10 text-[#00b156]" />
          </div>
          <h2 className="text-xl font-black text-white">Sự kiện đã được tạo thành công!</h2>
          <p className="mt-2 text-xs text-[#9ca3af] leading-relaxed">
            Sự kiện của bạn đã được gửi đi duyệt. Lịch diễn và các loại vé sẽ sẵn sàng khi sự kiện được xuất bản.
          </p>
          <div className="mt-8 flex gap-3">
            <button type="button" onClick={() => navigate('/')}
              className="rounded-xl border border-[#1f2937] px-5 py-2.5 text-xs font-bold text-white hover:border-[#00b156] hover:text-[#00b156] transition">
              Quay về trang chủ
            </button>
            <button type="button" onClick={() => navigate('/my-events')}
              className="rounded-xl bg-[#00b156] px-5 py-2.5 text-xs font-bold text-white hover:bg-[#009647] transition">
              Xem sự kiện của tôi
            </button>
          </div>
        </div>
      </div>
    );
  }

  // ── Main Layout ───────────────────────────────────────────────────────────
  const stepTabs = (
    <nav className="flex items-center justify-center gap-0">
      {STEPS.map(({ label }, idx) => {
        const isDone = idx < step;
        const isActive = idx === step;
        return (
          <button
            key={label}
            type="button"
            onClick={() => idx < step && setStep(idx)}
            disabled={idx > step}
            className={`relative flex items-center gap-1.5 px-4 h-14 text-[11px] font-bold whitespace-nowrap transition border-b-2 ${
              isActive
                ? 'text-[#22c55e] border-[#22c55e]'
                : isDone
                  ? 'text-[#9ca3af] border-transparent hover:text-white cursor-pointer'
                  : 'text-[#4b5563] border-transparent cursor-not-allowed'
            }`}
          >
            <span className={`flex h-5 w-5 items-center justify-center rounded-full text-[10px] font-black ${
              isDone ? 'bg-[#22c55e] text-black' : isActive ? 'bg-[#22c55e] text-black' : 'bg-[#1f2937] text-[#6b7280]'
            }`}>
              {isDone ? '✓' : idx + 1}
            </span>
            {label}
          </button>
        );
      })}
    </nav>
  );

  const stepActions = (
    <>
      <button
        type="button"
        onClick={handleSaveDraft}
        disabled={savingDraft}
        className="inline-flex items-center gap-1.5 rounded-lg border border-[#1f2937] bg-transparent px-4 py-2 text-xs font-bold text-white hover:border-[#22c55e] hover:text-[#22c55e] transition disabled:opacity-50 disabled:pointer-events-none"
      >
        {savingDraft ? (
          <><Loader2 className="h-3.5 w-3.5 animate-spin" />Đang lưu...</>
        ) : (
          <>Lưu</>
        )}
      </button>
      {step < STEPS.length - 1 ? (
        <button
          type="button"
          onClick={nextStep}
          disabled={!canContinue()}
          className="rounded-lg bg-[#22c55e] hover:brightness-110 px-4 py-2 text-xs font-bold text-black disabled:opacity-50 disabled:pointer-events-none transition"
        >
          Tiếp tục
        </button>
      ) : (
        <button
          type="button"
          onClick={handleSubmit}
          disabled={submitting}
          className="inline-flex items-center gap-1.5 rounded-lg bg-[#22c55e] hover:brightness-110 px-4 py-2 text-xs font-bold text-black disabled:opacity-50 disabled:pointer-events-none transition"
        >
          {submitting ? (
            <><Loader2 className="h-3.5 w-3.5 animate-spin" />Đang gửi...</>
          ) : (
            <>Gửi duyệt</>
          )}
        </button>
      )}
    </>
  );

  const handleSidebarNav = (item: OrganizerNavItem) => {
    if (item === 'events') {
      navigate('/my-events');
      return;
    }
    // reports / terms — chưa có màn hình, giữ nguyên
  };

  return (
    <OrganizerLayout
      activeItem="events"
      title={
        <span className="block truncate text-sm font-bold text-white">
          {basic.title.trim() || <span className="font-normal text-[#4b5563]">Sự kiện chưa đặt tên...</span>}
        </span>
      }
      headerCenter={stepTabs}
      headerActions={stepActions}
      onCreateEvent={() => undefined}
      onNavigate={handleSidebarNav}
      onNavigateAccount={onNavigateAccount}
      onLogout={onLogout}
    >
      <div className="bg-[#0c0f12] px-6 py-6">
        {submitError && (
          <div className="mb-5 rounded-xl border border-red-500/30 bg-red-500/10 px-4 py-3 text-xs text-red-400">
            {submitError}
          </div>
        )}

        {step === 0 && (
          <StepBasicInfo
            data={basic}
            onChange={(patch) => setBasic((s) => ({ ...s, ...patch }))}
            onUpload={handleUpload}
            uploadingType={uploadingType}
          />
        )}
        {step === 1 && (
          <StepSchedule
            shows={shows}
            onChange={(newShows) => setShows(newShows)}
            onUploadTicketImage={handleUploadTicketImage}
            uploadingTicket={uploadingTicket}
            mapSections={mapSections}
          />
        )}
        {step === 2 && (
          <StepSettings
            data={settings}
            onChange={(patch) => setSettings((s) => ({ ...s, ...patch }))}
          />
        )}
        {step === 3 && (
          <StepReview
            data={{ basic, shows, settings, bank }}
            onChangeBank={(patch) => setBank((s) => ({ ...s, ...patch }))}
          />
        )}

        {/* Bottom nav: Prev / Continue */}
        <div className="mt-8 flex items-center justify-between">
          <button
            type="button"
            onClick={step > 0 ? prevStep : onClose}
            className="text-xs text-[#6b7280] hover:text-white transition flex items-center gap-1"
          >
            ← {step > 0 ? 'Quay lại bước trước' : 'Đóng'}
          </button>

          {step < STEPS.length - 1 ? (
            <button
              type="button"
              onClick={nextStep}
              disabled={!canContinue()}
              className="rounded-xl bg-[#22c55e] hover:brightness-110 px-6 py-2.5 text-xs font-bold text-black disabled:opacity-50 disabled:pointer-events-none transition"
            >
              Tiếp theo →
            </button>
          ) : (
            <button
              type="button"
              onClick={handleSubmit}
              disabled={submitting}
              className="inline-flex items-center gap-2 rounded-xl bg-[#22c55e] hover:brightness-110 px-6 py-2.5 text-xs font-bold text-black disabled:opacity-50 disabled:pointer-events-none transition"
            >
              {submitting ? (
                <><Loader2 className="h-4 w-4 animate-spin" />Đang gửi...</>
              ) : (
                <>Gửi duyệt sự kiện</>
              )}
            </button>
          )}
        </div>
      </div>
    </OrganizerLayout>
  );
}