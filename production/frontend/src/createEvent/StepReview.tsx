import {
  Calendar,
  Info,
  Landmark,
  MapPin,
  Tag,
  User,
} from 'lucide-react';
import type { BasicInfoData } from './StepBasicInfo';
import type { ShowData } from './StepSchedule';
import type { SettingsData } from './StepVenue';
import { getCategoryName } from '../shared/eventCategories';
import { formatAmount } from '../shared/money';
import ScopedMediaImage from '../shared/ScopedMediaImage';

export interface BankInfoData {
  bankName: string;
  accountNumber: string;
  accountHolder: string;
  bankBranch: string;
}

export interface ReviewData {
  basic: BasicInfoData;
  shows: ShowData[];
  settings: SettingsData;
  bank: BankInfoData;
}

interface StepReviewProps {
  data: ReviewData;
  onChangeBank: (patch: Partial<BankInfoData>) => void;
  readOnly?: boolean;
  onOpenMapEditor?: () => void;
}

function formatLocal(isoLocal: string): string {
  if (!isoLocal) return '—';
  const d = new Date(isoLocal);
  if (Number.isNaN(d.getTime())) return isoLocal;
  return d.toLocaleString('vi-VN', {
    weekday: 'long',
    day: '2-digit',
    month: '2-digit',
    year: 'numeric',
    hour: '2-digit',
    minute: '2-digit',
  });
}

export default function StepReview({ data, onChangeBank, readOnly = false, onOpenMapEditor }: StepReviewProps) {
  const { basic, shows, settings, bank } = data;

  const venueName =
    basic.mode === 'Online'
      ? 'Sự kiện online'
      : [basic.venueName, basic.province, basic.district, basic.ward, basic.addressDetail]
          .filter(Boolean)
          .join(', ') || 'Chưa cấu hình địa điểm';

  return (
    <fieldset disabled={readOnly} className="space-y-8">
      {/* SECTION 1: BANK INFO INPUT */}
      <div className="rounded-xl border border-border bg-base-light/30 p-5 space-y-4">
        <div>
          <h3 className="text-sm font-bold text-ink flex items-center gap-2">
            <Landmark className="h-5 w-5 text-accent" />
            Thông tin thanh toán (Bank Account)
          </h3>
          <p className="text-[11px] text-muted mt-0.5">Nhập tài khoản ngân hàng của Ban tổ chức để đối soát và nhận tiền bán vé.</p>
        </div>

        <div className="grid gap-4 md:grid-cols-2">
          <div>
            <label htmlFor="bk-name" className="mb-1 block text-xs font-semibold text-ink">Tên ngân hàng *</label>
            <input
              id="bk-name"
              type="text"
              value={bank.bankName}
              onChange={(e) => onChangeBank({ bankName: e.target.value })}
              placeholder="VD: Vietcombank, Techcombank..."
              className="w-full rounded-lg border border-border bg-base px-3 py-2 text-xs text-ink outline-none transition focus:border-accent"
            />
          </div>
          <div>
            <label htmlFor="bk-branch" className="mb-1 block text-xs font-semibold text-ink">Chi nhánh *</label>
            <input
              id="bk-branch"
              type="text"
              value={bank.bankBranch}
              onChange={(e) => onChangeBank({ bankBranch: e.target.value })}
              placeholder="VD: Chi nhánh Nam Sài Gòn"
              className="w-full rounded-lg border border-border bg-base px-3 py-2 text-xs text-ink outline-none transition focus:border-accent"
            />
          </div>
        </div>

        <div className="grid gap-4 md:grid-cols-2">
          <div>
            <label htmlFor="bk-acc" className="mb-1 block text-xs font-semibold text-ink">Số tài khoản *</label>
            <input
              id="bk-acc"
              type="text"
              value={bank.accountNumber}
              onChange={(e) => onChangeBank({ accountNumber: e.target.value })}
              placeholder="VD: 0071000..."
              className="w-full rounded-lg border border-border bg-base px-3 py-2 text-xs text-ink outline-none transition focus:border-accent"
            />
          </div>
          <div>
            <label htmlFor="bk-holder" className="mb-1 block text-xs font-semibold text-ink">Tên chủ tài khoản *</label>
            <input
              id="bk-holder"
              type="text"
              value={bank.accountHolder}
              onChange={(e) => onChangeBank({ accountHolder: e.target.value.toUpperCase() })}
              placeholder="VD: NGUYEN VAN A (Viết hoa không dấu)"
              className="w-full rounded-lg border border-border bg-base px-3 py-2 text-xs text-ink outline-none transition focus:border-accent"
            />
          </div>
        </div>
      </div>

      {basic.mode === 'Offline' && onOpenMapEditor && (
        <div className="rounded-xl border border-accent/25 bg-accent-soft/20 p-5 flex flex-col gap-3 sm:flex-row sm:items-center sm:justify-between">
          <div className="flex items-start gap-2.5">
            <MapPin className="mt-0.5 h-5 w-5 shrink-0 text-accent" />
            <div>
              <h3 className="text-sm font-bold text-ink">Sơ đồ ghế</h3>
              <p className="mt-1 text-[11px] text-muted">
                Sự kiện trực tiếp cần một map version trước khi gửi duyệt. Hãy tạo hoặc cập nhật sơ đồ của venue trước.
              </p>
            </div>
          </div>
          <button
            type="button"
            onClick={onOpenMapEditor}
            className="shrink-0 rounded-lg border border-accent/50 px-3 py-2 text-xs font-bold text-accent transition hover:bg-accent/10"
          >
            Cấu hình sơ đồ ghế
          </button>
        </div>
      )}

      {/* SECTION 2: COMPREHENSIVE EVENT SUMMARY */}
      <div className="space-y-4">
        <h3 className="text-sm font-bold text-ink uppercase tracking-wider">XEM LẠI THÔNG TIN SỰ KIỆN</h3>
        
        {/* Banner Grid */}
        <div className="grid gap-4 grid-cols-2">
          <div>
            <span className="mb-1 block text-[10px] font-bold text-muted uppercase">Banner PC</span>
            {basic.bannerPcPreview || basic.bannerPcMediaId ? (
              <ScopedMediaImage mediaId={basic.bannerPcMediaId} fallbackSrc={basic.bannerPcPreview} alt="PC Banner preview" className="aspect-[16/9] w-full object-cover rounded-lg border border-border" />
            ) : (
              <div className="aspect-[16/9] w-full flex items-center justify-center rounded-lg border border-dashed border-border bg-base text-xs text-dim">
                Chưa có ảnh banner PC
              </div>
            )}
          </div>
          <div>
            <span className="mb-1 block text-[10px] font-bold text-muted uppercase">Banner Di Động</span>
            {basic.bannerMobilePreview || basic.bannerMobileMediaId ? (
              <ScopedMediaImage mediaId={basic.bannerMobileMediaId} fallbackSrc={basic.bannerMobilePreview} alt="Mobile Banner preview" className="aspect-[16/9] w-full object-cover rounded-lg border border-border" />
            ) : (
              <div className="aspect-[16/9] w-full flex items-center justify-center rounded-lg border border-dashed border-border bg-base text-xs text-dim">
                Chưa có ảnh banner di động
              </div>
            )}
          </div>
        </div>

        {/* Basic & Organizer */}
        <div className="rounded-xl border border-border bg-base p-4 divide-y divide-border/60 space-y-3">
          <div className="grid gap-2">
            <div className="text-xs font-bold text-ink flex items-center gap-2">
              <Tag className="h-4 w-4 text-accent" />
              {basic.title || 'Sự kiện chưa đặt tên'}
            </div>
            <div className="text-[11px] text-muted flex flex-wrap gap-x-4 gap-y-1">
              <span>Thể loại: <strong className="text-ink">{getCategoryName(basic.category)}</strong></span>
              <span>Hình thức: <strong className="text-ink">{basic.mode === 'Online' ? 'Trực tuyến' : 'Trực tiếp'}</strong></span>
            </div>
            {basic.mode === 'Offline' && (
              <div className="text-[11px] text-muted flex items-start gap-1">
                <MapPin className="h-3.5 w-3.5 text-dim mt-0.5 shrink-0" />
                <span>{venueName}</span>
              </div>
            )}
            {basic.description && (
              <p className="text-xs text-muted leading-relaxed whitespace-pre-line border-t border-border/40 pt-2.5 mt-1">
                {basic.description}
              </p>
            )}
          </div>

          <div className="pt-3 flex gap-3 items-center">
            {basic.organizerLogoPreview || basic.organizerLogoMediaId ? (
              <ScopedMediaImage mediaId={basic.organizerLogoMediaId} fallbackSrc={basic.organizerLogoPreview} alt="Organizer" className="h-10 w-10 rounded-full object-cover border border-border" />
            ) : (
              <div className="h-10 w-10 rounded-full bg-base-dark flex items-center justify-center text-xs font-bold text-accent">
                {basic.organizerName.slice(0, 2).toUpperCase()}
              </div>
            )}
            <div>
              <p className="text-xs font-bold text-ink flex items-center gap-1">
                <User className="h-3.5 w-3.5 text-accent" />
                {basic.organizerName || 'Chưa nhập tên nhà tổ chức'}
              </p>
              {basic.organizerInfo && (
                <p className="text-[10px] text-muted mt-0.5 line-clamp-1">{basic.organizerInfo}</p>
              )}
            </div>
          </div>
        </div>

        {/* Shows and Tickets summary */}
        <div className="rounded-xl border border-border bg-base p-4 space-y-4">
          <h4 className="text-xs font-bold text-ink flex items-center gap-1.5 border-b border-border/50 pb-2">
            <Calendar className="h-4 w-4 text-accent" />
            LỊCH DIỄN & LOẠI VÉ ({shows.length} lịch diễn)
          </h4>

          {shows.length === 0 ? (
            <p className="text-xs text-muted">Chưa tạo lịch diễn nào.</p>
          ) : (
            <div className="space-y-4">
              {shows.map((show, idx) => (
                <div key={show.id} className="text-xs space-y-2">
                  <div className="font-bold text-accent">
                    Khung giờ #{idx + 1}: {formatLocal(show.startAt)} — {formatLocal(show.endAt)}
                  </div>
                  {show.ticketTypes.length === 0 ? (
                    <p className="text-[11px] text-muted italic pl-4">Chưa có vé nào được tạo.</p>
                  ) : (
                    <div className="pl-4 space-y-1.5">
                      {show.ticketTypes.map((ticket) => (
                        <div key={ticket.id} className="flex justify-between items-center bg-base-light/30 px-3 py-1.5 rounded border border-border/50 text-[11px]">
                          <span className="font-bold text-ink">{ticket.name}</span>
                          <span className="text-muted">
                            Giá: <strong className="text-accent">{ticket.price === 0 ? 'Miễn phí' : formatAmount(ticket.price, basic.currency)}</strong> •
                            Số lượng: <strong>{ticket.capacity} vé</strong>
                          </span>
                        </div>
                      ))}
                    </div>
                  )}
                </div>
              ))}
            </div>
          )}
        </div>

        {/* Settings summary */}
        <div className="rounded-xl border border-border bg-base p-4 grid gap-4 md:grid-cols-2">
          <div className="text-xs space-y-1">
            <span className="font-bold text-ink uppercase tracking-wider block text-[10px] text-muted mb-1">Cài đặt vé</span>
            <p>Hình thức: <strong>{settings.deliveryMode === 'E-Ticket' ? 'Vé điện tử (QR Code)' : 'Vé giấy'}</strong></p>
            <p>Chính sách: <strong>{settings.refundPolicy === 'No-Refund' ? 'Không hoàn tiền' : 'Cho phép hoàn tiền'}</strong></p>
          </div>
          <div className="text-xs space-y-1">
            <span className="font-bold text-ink uppercase tracking-wider block text-[10px] text-muted mb-1">Hỗ trợ kỹ thuật</span>
            <p>Người liên hệ: <strong>{settings.supportContactName || '—'}</strong></p>
            <p>Điện thoại: <strong>{settings.supportContactPhone || '—'}</strong></p>
          </div>
        </div>
      </div>

      <div className="flex items-start gap-2.5 rounded-xl border border-accent/25 bg-accent-soft/30 px-4 py-3 text-xs text-muted">
        <Info className="mt-0.5 h-4 w-4 shrink-0 text-accent animate-pulse" />
        <span>
          Bấm <strong className="text-ink">Gửi duyệt sự kiện</strong> để hoàn tất. Quá trình kiểm duyệt của Ticketbox có thể kéo dài 1-2 ngày làm việc.
        </span>
      </div>
    </fieldset>
  );
}
