import { useState } from 'react';
import { X } from 'lucide-react';

// ============================================================
// Vị trí hiển thị các ảnh — modal hướng dẫn
// Mỗi tab ứng với một cặp ảnh (ảnh sự kiện + ảnh nền sự kiện).
// Ảnh import từ src/assets/img/event-position/ — Vite bundle
// và phục vụ từ server (không dùng file:// local).
// ============================================================

import homeSpecialEvent from '../assets/img/event-position/home-special-event.png';
import homeSpecialBg from '../assets/img/event-position/home-special-bg.png';
import pdfTicketEvent from '../assets/img/event-position/pdf-ticket-event.png';
import pdfTicketBg from '../assets/img/event-position/pdf-ticket-bg.png';

export type ImagePositionTabKey = 'home-special' | 'pdf-ticket';

interface ImagePositionTab {
  key: ImagePositionTabKey;
  label: string;
  eventImage: string;
  bgImage: string;
}

const TABS: ImagePositionTab[] = [
  {
    key: 'home-special',
    label: 'Trang chủ - Sự kiện đặc biệt',
    eventImage: homeSpecialBg,
    bgImage: homeSpecialEvent,
  },
  {
    key: 'pdf-ticket',
    label: 'PDF vé',
    eventImage: pdfTicketEvent,
    bgImage: pdfTicketBg,
  },
];

interface ImagePositionModalProps {
  open: boolean;
  onClose: () => void;
}

export function ImagePositionModal({ open, onClose }: ImagePositionModalProps) {
  const [activeTab, setActiveTab] = useState<ImagePositionTabKey>('home-special');

  if (!open) return null;

  const tab = TABS.find((t) => t.key === activeTab) ?? TABS[0];

  const renderImage = (label: string, src: string) => {
    return (
      <div className="overflow-hidden rounded-xl border border-[#3a3b3d] bg-[#1f2022]">
        <div className="relative h-[170px] bg-[#1a1b1d]">
          <img
            src={src}
            alt={label}
            className="h-full w-full object-cover"
          />
        </div>
      </div>
    );
  };

  return (
    <div
      className="fixed inset-0 z-[100] flex items-center justify-center bg-black/70 px-4 backdrop-blur-sm"
      onClick={onClose}
      role="dialog"
      aria-modal="true"
      aria-label="Vị trí hiển thị các ảnh"
    >
      <div
        className="w-full max-w-2xl overflow-hidden rounded-2xl bg-[#28292b] shadow-2xl"
        onClick={(e) => e.stopPropagation()}
      >
        {/* ── Header: nút đóng + tiêu đề căn giữa ── */}
        <div className="relative border-b border-[#3a3b3d] px-6 py-4">
          <button
            type="button"
            onClick={onClose}
            aria-label="Đóng"
            className="absolute right-4 top-1/2 grid h-8 w-8 -translate-y-1/2 place-items-center rounded-full text-[#9ca3af] transition hover:bg-white/10 hover:text-white"
          >
            <X className="h-5 w-5" />
          </button>
          <h2 className="text-center text-sm font-bold text-white">
            Vị trí hiển thị các ảnh
          </h2>
        </div>

        {/* ── Body ── */}
        <div className="max-h-[70vh] space-y-6 overflow-y-auto px-6 py-5">
          {/* Tab switcher */}
          <div className="flex gap-5 border-b border-[#3a3b3d]">
            {TABS.map((t) => (
              <button
                key={t.key}
                type="button"
                onClick={() => setActiveTab(t.key)}
                className={`relative pb-2.5 text-xs font-bold transition ${
                  activeTab === t.key ? 'text-[#00e676]' : 'text-[#9ca3af] hover:text-white'
                }`}
              >
                {t.label}
                {activeTab === t.key && (
                  <span className="absolute inset-x-0 bottom-0 h-0.5 rounded-full bg-emerald-500" />
                )}
              </button>
            ))}
          </div>

          {/* Phần 1: Ảnh sự kiện */}
          <section>
            <h3 className="mb-2.5 text-xs font-bold uppercase tracking-wider text-[#c9cacc]">
              Ảnh sự kiện
            </h3>
            {renderImage('Ảnh sự kiện', tab.eventImage)}
          </section>

          {/* Phần 2: Ảnh nền sự kiện */}
          <section>
            <h3 className="mb-2.5 text-xs font-bold uppercase tracking-wider text-[#c9cacc]">
              Ảnh nền sự kiện
            </h3>
            {renderImage('Ảnh nền sự kiện', tab.bgImage)}
          </section>
        </div>
      </div>
    </div>
  );
}

/**
 * Nút bấm mẫu trigger modal — dùng để test hoặc nhúng vào form.
 * (StepBasicInfo dùng link "Xem vị trí hiển thị các ảnh" làm trigger,
 * nên component này chỉ để demo/kiểm thử độc lập.)
 */
export function ImagePositionModalTrigger() {
  const [open, setOpen] = useState(false);
  return (
    <>
      <button
        type="button"
        onClick={() => setOpen(true)}
        className="rounded-lg bg-[#00b156] px-4 py-2 text-xs font-bold text-white transition hover:bg-[#009647]"
      >
        Xem vị trí hiển thị các ảnh
      </button>
      <ImagePositionModal open={open} onClose={() => setOpen(false)} />
    </>
  );
}