import { Mail, PhoneCall, Search, ShieldAlert, Ticket, Info } from 'lucide-react';

export interface SettingsData {
  deliveryMode: 'E-Ticket' | 'Paper-Ticket';
  refundPolicy: 'No-Refund' | 'Refundable';
  supportContactName: string;
  supportContactPhone: string;
  seoKeywords: string;
}

interface StepSettingsProps {
  data: SettingsData;
  onChange: (patch: Partial<SettingsData>) => void;
  readOnly?: boolean;
}

export default function StepSettings({ data, onChange, readOnly = false }: StepSettingsProps) {
  return (
    <fieldset disabled={readOnly} className="space-y-6">
      <div>
        <h3 className="text-base font-bold text-ink flex items-center gap-2 border-b border-border pb-3">
          <Ticket className="h-5 w-5 text-accent" />
          Cài đặt sự kiện & Vé
        </h3>
        <p className="text-xs text-muted mt-0.5">Cấu hình các tùy chọn giao vé, chính sách hoàn trả và thông tin hỗ trợ kỹ thuật.</p>
      </div>

      {/* Delivery Mode Toggle */}
      <div>
        <label className="mb-2 block text-sm font-semibold text-ink">Hình thức nhận vé *</label>
        <div className="grid grid-cols-2 gap-4">
          <button
            type="button"
            onClick={() => onChange({ deliveryMode: 'E-Ticket' })}
            className={`flex flex-col items-start gap-1.5 rounded-xl border p-4 text-left transition ${
              data.deliveryMode === 'E-Ticket'
                ? 'border-accent bg-accent/5 shadow-glow'
                : 'border-border bg-base hover:border-accent/40'
            }`}
          >
            <span className="text-xs font-bold text-ink flex items-center gap-1.5">
              <Ticket className={`h-4 w-4 ${data.deliveryMode === 'E-Ticket' ? 'text-accent' : 'text-dim'}`} />
              Vé điện tử (E-Ticket)
            </span>
            <span className="text-[10px] text-muted leading-relaxed">
              Mã QR-code được gửi trực tiếp qua Email. Khách hàng quét mã tại cổng kiểm soát.
            </span>
          </button>
          <button
            type="button"
            onClick={() => onChange({ deliveryMode: 'Paper-Ticket' })}
            className={`flex flex-col items-start gap-1.5 rounded-xl border p-4 text-left transition ${
              data.deliveryMode === 'Paper-Ticket'
                ? 'border-accent bg-accent/5 shadow-glow'
                : 'border-border bg-base hover:border-accent/40'
            }`}
          >
            <span className="text-xs font-bold text-ink flex items-center gap-1.5">
              <Mail className={`h-4 w-4 ${data.deliveryMode === 'Paper-Ticket' ? 'text-accent' : 'text-dim'}`} />
              Vé giấy (Paper-Ticket)
            </span>
            <span className="text-[10px] text-muted leading-relaxed">
              In vé giấy và chuyển phát nhanh tận nhà cho khách hàng (phù hợp với sự kiện lưu niệm).
            </span>
          </button>
        </div>
      </div>

      {/* Refund Policy */}
      <div>
        <label className="mb-2 block text-sm font-semibold text-ink">Chính sách hoàn trả vé *</label>
        <div className="grid grid-cols-2 gap-4">
          <button
            type="button"
            onClick={() => onChange({ refundPolicy: 'No-Refund' })}
            className={`flex flex-col items-start gap-1.5 rounded-xl border p-4 text-left transition ${
              data.refundPolicy === 'No-Refund'
                ? 'border-accent bg-accent/5 shadow-glow'
                : 'border-border bg-base hover:border-accent/40'
            }`}
          >
            <span className="text-xs font-bold text-ink flex items-center gap-1.5">
              <ShieldAlert className={`h-4 w-4 ${data.refundPolicy === 'No-Refund' ? 'text-accent' : 'text-dim'}`} />
              Không hoàn trả vé
            </span>
            <span className="text-[10px] text-muted leading-relaxed">
              Vé đã mua không được hoàn lại tiền hoặc quy đổi sang các hình thức khác trong mọi trường hợp.
            </span>
          </button>
          <button
            type="button"
            onClick={() => onChange({ refundPolicy: 'Refundable' })}
            className={`flex flex-col items-start gap-1.5 rounded-xl border p-4 text-left transition ${
              data.refundPolicy === 'Refundable'
                ? 'border-accent bg-accent/5 shadow-glow'
                : 'border-border bg-base hover:border-accent/40'
            }`}
          >
            <span className="text-xs font-bold text-ink flex items-center gap-1.5">
              <ShieldAlert className={`h-4 w-4 ${data.refundPolicy === 'Refundable' ? 'text-accent' : 'text-dim'}`} />
              Cho phép hoàn tiền
            </span>
            <span className="text-[10px] text-muted leading-relaxed">
              Được phép yêu cầu hoàn tiền trước khi sự kiện diễn ra tối thiểu 48 tiếng (áp dụng phí 10%).
            </span>
          </button>
        </div>
      </div>

      {/* Support Contact */}
      <div className="rounded-xl border border-border bg-base-light/30 p-4 space-y-3">
        <label className="text-xs font-bold text-ink flex items-center gap-1.5">
          <PhoneCall className="h-4 w-4 text-accent" />
          THÔNG TIN LIÊN HỆ HỖ TRỢ
        </label>
        
        <div className="grid gap-4 md:grid-cols-2">
          <div>
            <label htmlFor="ct-name" className="mb-1 block text-[10px] font-semibold text-ink">Tên người liên hệ *</label>
            <input
              id="ct-name"
              type="text"
              value={data.supportContactName}
              onChange={(e) => onChange({ supportContactName: e.target.value })}
              placeholder="VD: Bộ phận CSKH Ticketbox"
              className="w-full rounded-lg border border-border bg-base px-3 py-2 text-xs text-ink outline-none transition focus:border-accent"
            />
          </div>
          <div>
            <label htmlFor="ct-phone" className="mb-1 block text-[10px] font-semibold text-ink">Số điện thoại liên hệ *</label>
            <input
              id="ct-phone"
              type="text"
              value={data.supportContactPhone}
              onChange={(e) => onChange({ supportContactPhone: e.target.value })}
              placeholder="VD: 1900 6408"
              className="w-full rounded-lg border border-border bg-base px-3 py-2 text-xs text-ink outline-none transition focus:border-accent"
            />
          </div>
        </div>
      </div>

      {/* SEO keywords */}
      <div>
        <label htmlFor="seo" className="mb-1.5 block text-sm font-semibold text-ink flex items-center gap-2">
          <Search className="h-4 w-4 text-accent" />
          Từ khóa tìm kiếm (SEO Keywords)
        </label>
        <input
          id="seo"
          type="text"
          value={data.seoKeywords}
          onChange={(e) => onChange({ seoKeywords: e.target.value })}
          placeholder="VD: ca nhac, live concert, acoustic, sai gon (ngăn cách bởi dấu phẩy)"
          className="w-full rounded-xl border border-border bg-base px-4 py-3 text-sm text-ink outline-none transition focus:border-accent"
        />
        <p className="mt-1 text-[10px] text-dim">Giúp khách hàng dễ dàng tìm kiếm sự kiện của bạn trên công cụ tìm kiếm của Ticketbox & Google.</p>
      </div>

      <div className="flex items-start gap-2.5 rounded-xl border border-accent/20 bg-accent-soft/30 px-4 py-3 text-xs text-muted">
        <Info className="mt-0.5 h-4 w-4 shrink-0 text-accent" />
        <span>
          Cài đặt nhận vé và chính sách hoàn trả sẽ được hiển thị công khai trên trang sự kiện của bạn.
        </span>
      </div>
    </fieldset>
  );
}
