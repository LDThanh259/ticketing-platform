import { useCallback, useState } from 'react';
import {
  CheckCircle,
  Loader2,
  Layers,
  FileText,
  LayoutDashboard,
} from 'lucide-react';
import { useAuth } from '../shared/auth';
import { catalogApi, uploadMediaFile } from '../shared/catalogApi';
import StepBasicInfo, { type BasicInfoData } from './StepBasicInfo';
import StepSchedule, { type ShowData } from './StepSchedule';
import StepSettings, { type SettingsData } from './StepVenue';
import StepReview, { type BankInfoData } from './StepReview';

const STEPS = [
  { label: 'Thông tin sự kiện', short: '1' },
  { label: 'Thời gian & Loại vé', short: '2' },
  { label: 'Cài đặt', short: '3' },
  { label: 'Thông tin thanh toán', short: '4' },
];

interface CreateEventPageProps {
  onClose: () => void;
  onCreated: (eventId: string) => void;
}

export default function CreateEventPage({ onClose, onCreated }: CreateEventPageProps) {
  const { isAuthenticated, login, session } = useAuth();

  // Modals and UI States
  const [showPolicyModal, setShowPolicyModal] = useState(true);
  const [step, setStep] = useState(0);
  const [submitting, setSubmitting] = useState(false);
  const [uploadingType, setUploadingType] = useState<'pc' | 'mobile' | 'logo' | null>(null);
  const [uploadingTicket, setUploadingTicket] = useState(false);
  const [submitError, setSubmitError] = useState<string | null>(null);
  const [createdId, setCreatedId] = useState<string | null>(null);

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

  // Submit
  const handleSubmit = useCallback(async () => {
    if (!isAuthenticated) { login(); return; }
    setSubmitting(true);
    setSubmitError(null);
    try {
      let venueId: string | undefined;
      if (basic.mode === 'Offline' && basic.venueName.trim()) {
        const createdVenue = await catalogApi.createVenue({
          name: basic.venueName.trim(),
          province: basic.province || undefined,
          district: basic.district || undefined,
          ward: basic.ward || undefined,
          addressDetail: basic.addressDetail || undefined,
        });
        venueId = createdVenue.id;
      }

      const startTimes = shows.map((s) => new Date(s.startAt).getTime()).filter(Boolean);
      const endTimes = shows.map((s) => new Date(s.endAt).getTime()).filter(Boolean);
      const minStart = startTimes.length > 0 ? new Date(Math.min(...startTimes)).toISOString() : new Date().toISOString();
      const maxEnd = endTimes.length > 0 ? new Date(Math.max(...endTimes)).toISOString() : new Date(Date.now() + 86400000).toISOString();

      const event = await catalogApi.createEvent({
        title: basic.title.trim(),
        description: basic.description.trim() || undefined,
        category: basic.category,
        // Backend serializes EventMode as number: 0 = Offline, 1 = Online
        mode: basic.mode === 'Online' ? 1 : 0,
        venueId,
        bannerMediaId: basic.bannerPcMediaId,
        organizerName: basic.organizerName.trim() || undefined,
        organizerInfo: basic.organizerInfo.trim() || undefined,
        organizerLogoMediaId: basic.organizerLogoMediaId,
        startAt: minStart,
        endAt: maxEnd,
      });

      for (const show of shows) {
        const createdShow = await catalogApi.createShow(event.id, {
          startAt: new Date(show.startAt).toISOString(),
          endAt: new Date(show.endAt).toISOString(),
        });
        for (const ticket of show.ticketTypes) {
          await catalogApi.createTicketType(createdShow.id, {
            name: ticket.name,
            price: ticket.price,
            capacity: ticket.capacity,
            minPerOrder: ticket.minPerOrder,
            maxPerOrder: ticket.maxPerOrder,
            saleStartAt: new Date(ticket.saleStartAt).toISOString(),
            saleEndAt: new Date(ticket.saleEndAt).toISOString(),
          });
        }
      }

      try { await catalogApi.submitEvent(event.id); } catch { /* ok if fails */ }
      setCreatedId(event.id);
      onCreated(event.id);
    } catch (err) {
      setSubmitError(err instanceof Error ? err.message : 'Tạo sự kiện thất bại. Vui lòng thử lại.');
    } finally {
      setSubmitting(false);
    }
  }, [isAuthenticated, login, basic, shows, onCreated]);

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
            <button type="button" onClick={onClose}
              className="rounded-xl border border-[#1f2937] px-5 py-2.5 text-xs font-bold text-white hover:border-[#00b156] hover:text-[#00b156] transition">
              Quay về trang chủ
            </button>
            <button type="button" onClick={() => window.location.reload()}
              className="rounded-xl bg-[#00b156] px-5 py-2.5 text-xs font-bold text-white hover:bg-[#009647] transition">
              Xem sự kiện của tôi
            </button>
          </div>
        </div>
      </div>
    );
  }

  // ── Main Layout ───────────────────────────────────────────────────────────
  return (
    <div className="flex h-screen bg-[#0c0f12] text-white overflow-hidden">

      {/* ── SIDEBAR ── */}
      <aside className="hidden md:flex w-52 bg-[#111417] border-r border-[#1f2937] flex-col shrink-0">
        {/* Logo row */}
        <div className="flex items-center justify-between px-4 py-4 border-b border-[#1f2937]">
          <div className="flex items-center gap-2">
            {/* Ticketbox-style logo */}
            <div className="flex h-7 w-7 items-center justify-center rounded bg-[#00b156] text-[10px] font-black text-white leading-none">
              tb
            </div>
            <span className="text-[11px] font-black uppercase tracking-wider text-white">Organizer Center</span>
          </div>
        </div>

        {/* Nav links */}
        <nav className="flex-1 px-3 py-4 space-y-0.5">
          {[
            { icon: <LayoutDashboard className="h-4 w-4" />, label: 'Sự kiện của tôi', active: true },
            { icon: <Layers className="h-4 w-4" />, label: 'Quản lý báo cáo', active: false },
            { icon: <FileText className="h-4 w-4" />, label: 'Điều khoản Ban tổ chức', active: false },
          ].map(({ icon, label, active }) => (
            <button
              key={label}
              type="button"
              className={`w-full flex items-center gap-3 px-3 py-2.5 rounded-lg text-[11px] font-semibold transition text-left ${
                active
                  ? 'bg-[#00b156]/10 text-[#00b156]'
                  : 'text-[#6b7280] hover:text-white hover:bg-[#1f2937]'
              }`}
            >
              {icon}
              {label}
            </button>
          ))}
        </nav>

        {/* Account footer */}
        <div className="px-4 py-3 border-t border-[#1f2937] flex items-center gap-2">
          <div className="h-7 w-7 rounded-full bg-[#00b156] flex items-center justify-center text-[10px] font-black text-white">
            {(session?.userName ?? session?.subject ?? 'T').slice(0, 1).toUpperCase()}
          </div>
          <span className="text-[10px] text-[#6b7280] truncate">
            {session?.userName ?? session?.subject ?? 'Tài khoản'}
          </span>
        </div>
      </aside>

      {/* ── MAIN AREA ── */}
      <div className="flex-1 flex flex-col min-w-0 overflow-hidden">

        {/* ── TOP HEADER BAR (sticky) ── */}
        <header className="flex items-center border-b border-[#1f2937] bg-[#111417] px-6 h-14 shrink-0 gap-4">
          {/* Left: event name display */}
          <div className="flex-1 min-w-0">
            <span className="text-sm font-bold text-white truncate block">
              {basic.title.trim() || <span className="text-[#4b5563] font-normal">Sự kiện chưa đặt tên...</span>}
            </span>
          </div>

          {/* Center: step tab bar */}
          <nav className="hidden md:flex items-center flex-1 justify-center gap-0">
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
                      ? 'text-[#00b156] border-[#00b156]'
                      : isDone
                        ? 'text-[#9ca3af] border-transparent hover:text-white cursor-pointer'
                        : 'text-[#4b5563] border-transparent cursor-not-allowed'
                  }`}
                >
                  <span className={`flex h-5 w-5 items-center justify-center rounded-full text-[10px] font-black ${
                    isDone ? 'bg-[#00b156] text-white' : isActive ? 'bg-[#00b156] text-white' : 'bg-[#1f2937] text-[#6b7280]'
                  }`}>
                    {isDone ? '✓' : idx + 1}
                  </span>
                  {label}
                </button>
              );
            })}
          </nav>

          {/* Right: action buttons */}
          <div className="flex items-center gap-2">
            <button
              type="button"
              onClick={() => { /* save draft — future */ }}
              className="rounded-lg border border-[#1f2937] bg-transparent px-4 py-1.5 text-xs font-bold text-white hover:border-[#00b156] hover:text-[#00b156] transition"
            >
              Lưu
            </button>
            {step < STEPS.length - 1 ? (
              <button
                type="button"
                onClick={nextStep}
                disabled={!canContinue()}
                className="rounded-lg bg-[#00b156] hover:bg-[#009647] px-4 py-1.5 text-xs font-bold text-white disabled:opacity-50 disabled:pointer-events-none transition"
              >
                Tiếp tục
              </button>
            ) : (
              <button
                type="button"
                onClick={handleSubmit}
                disabled={submitting}
                className="inline-flex items-center gap-1.5 rounded-lg bg-[#00b156] hover:bg-[#009647] px-4 py-1.5 text-xs font-bold text-white disabled:opacity-50 disabled:pointer-events-none transition"
              >
                {submitting ? (
                  <><Loader2 className="h-3.5 w-3.5 animate-spin" />Đang gửi...</>
                ) : (
                  <>Gửi duyệt</>
                )}
              </button>
            )}
          </div>
        </header>

        {/* ── SCROLLABLE CONTENT ── */}
        <main className="flex-1 overflow-y-auto bg-[#0c0f12] px-6 py-6">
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
                className="rounded-xl bg-[#00b156] hover:bg-[#009647] px-6 py-2.5 text-xs font-bold text-white disabled:opacity-50 disabled:pointer-events-none transition"
              >
                Tiếp theo →
              </button>
            ) : (
              <button
                type="button"
                onClick={handleSubmit}
                disabled={submitting}
                className="inline-flex items-center gap-2 rounded-xl bg-[#00b156] hover:bg-[#009647] px-6 py-2.5 text-xs font-bold text-white disabled:opacity-50 disabled:pointer-events-none transition"
              >
                {submitting ? (
                  <><Loader2 className="h-4 w-4 animate-spin" />Đang gửi...</>
                ) : (
                  <>Gửi duyệt sự kiện</>
                )}
              </button>
            )}
          </div>
        </main>
      </div>
    </div>
  );
}