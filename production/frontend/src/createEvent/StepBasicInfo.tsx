import { useEffect, useId, useState } from 'react';
import { useEditor, EditorContent } from '@tiptap/react';
import StarterKit from '@tiptap/starter-kit';
import { TextStyle } from '@tiptap/extension-text-style';
import { Color } from '@tiptap/extension-color';
import Underline from '@tiptap/extension-underline';
import TextAlign from '@tiptap/extension-text-align';
import { ImagePositionModal } from './ImagePositionModal';
import { EVENT_CATEGORIES } from '../shared/eventCategories';
import { CURRENCY_OPTIONS, type SupportedCurrency } from '../shared/money';
import ScopedMediaImage from '../shared/ScopedMediaImage';
import type { VenueDto } from '../shared/catalogApi';

import {
  Loader2,
  UploadCloud,
  X,
  ChevronDown,
  Globe,
  MapPin,
  Bold as BoldIcon,
  Italic as ItalicIcon,
  Underline as UnderlineIcon,
  AlignLeft,
  AlignCenter,
  AlignRight,
  AlignJustify,
  List,
  ListOrdered,
  Image as ImageIcon,
  Video,
} from 'lucide-react';

export interface BasicInfoData {
  title: string;
  category: string;
  description: string;
  mode: 'Offline' | 'Online';
  venueName: string;
  province: string;
  district: string;
  ward: string;
  addressDetail: string;
  organizerName: string;
  organizerInfo: string;
  bannerPcMediaId?: string;
  bannerPcPreview?: string;
  bannerMobileMediaId?: string;
  bannerMobilePreview?: string;
  organizerLogoMediaId?: string;
  organizerLogoPreview?: string;
  /** Tiền tệ của MỌI giá vé sự kiện. Event mới mặc định USD. */
  currency: SupportedCurrency;
}

interface StepBasicInfoProps {
  data: BasicInfoData;
  onChange: (patch: Partial<BasicInfoData>) => void;
  onUpload: (file: File, type: 'pc' | 'mobile' | 'logo') => Promise<void>;
  uploadingType: 'pc' | 'mobile' | 'logo' | null;
  venues?: VenueDto[];
  venuesLoadError?: boolean;
  selectedVenueId?: string;
  onVenueSelect?: (venueId: string) => void;
  venueMapStatus?: 'idle' | 'loading' | 'empty' | 'forbidden' | 'error';
  onRetryVenueMap?: () => void;
  readOnly?: boolean;
}

const LOCATION_DATA: Record<string, { districts: Record<string, string[]> }> = {
  'TP. Hồ Chí Minh': {
    districts: {
      'Quận 1': ['Phường Bến Nghé', 'Phường Bến Thành', 'Phường Phạm Ngũ Lão'],
      'Quận 3': ['Phường Võ Thị Sáu', 'Phường 1', 'Phường 2'],
      'TP. Thủ Đức': ['Phường Thảo Điền', 'Phường An Phú', 'Phường Linh Trung'],
    },
  },
  'Hà Nội': {
    districts: {
      'Quận Hoàn Kiếm': ['Phường Hàng Bạc', 'Phường Tràng Tiền'],
      'Quận Cầu Giấy': ['Phường Dịch Vọng', 'Phường Yên Hòa'],
    },
  },
};

const COLOR_OPTIONS = ['#ffffff', '#00b156', '#ef4444', '#eab308'];

export default function StepBasicInfo({
  data,
  onChange,
  onUpload,
  uploadingType,
  venues = [],
  venuesLoadError = false,
  selectedVenueId,
  onVenueSelect,
  venueMapStatus = 'idle',
  onRetryVenueMap,
  readOnly = false,
}: StepBasicInfoProps) {
  const fileInputId = useId();
  const mobileInputId = `${fileInputId}-mobile`;
  const pcInputId = `${fileInputId}-pc`;
  const logoInputId = `${fileInputId}-logo`;
  const [mobileDrag, setMobileDrag] = useState(false);
  const [pcDrag, setPcDrag] = useState(false);
  const [imagePosOpen, setImagePosOpen] = useState(false);

  const SafeEditorContent = EditorContent as unknown as React.FC<React.ComponentProps<typeof EditorContent>>;
  
  // Tiptap Editor setup
  const editor = useEditor({
    extensions: [
      StarterKit,
      TextStyle,
      Color,
      Underline,
      TextAlign.configure({ types: ['heading', 'paragraph'] }),
    ],
    content: data.description || '',
    editable: !readOnly,
    onUpdate: ({ editor }) => {
      onChange({ description: editor.getHTML() });
    },
    editorProps: {
      attributes: {
        class:
          'prose prose-invert max-w-none focus:outline-none min-h-[320px] px-5 py-4 text-sm text-gray-200 leading-relaxed',
      },
    },
  });

  // Sync loaded description to editor when fetched asynchronously
  useEffect(() => {
    if (editor && data.description && editor.getHTML() !== data.description) {
      editor.commands.setContent(data.description);
    }
  }, [editor, data.description]);

  // Sync readOnly state to editor
  useEffect(() => {
    if (editor) {
      editor.setEditable(!readOnly);
    }
  }, [editor, readOnly]);

  const pick = (file: File | undefined, type: 'pc' | 'mobile' | 'logo') => {
    if (!file) return;
    void onUpload(file, type);
  };

  const availableDistricts = data.province && LOCATION_DATA[data.province]
    ? Object.keys(LOCATION_DATA[data.province].districts)
    : [];

  const availableWards = data.province && data.district && LOCATION_DATA[data.province]?.districts[data.district]
    ? LOCATION_DATA[data.province].districts[data.district]
    : [];

  return (
    <fieldset disabled={readOnly} className="w-full space-y-6">

      {/* ── SECTION: Upload hình ảnh ── */}
      <div className="rounded-xl bg-[#14181f] border border-[#1f2937] overflow-hidden">
        <div className="flex items-center gap-3 px-5 py-3.5 border-b border-[#1f2937]">
          <span className="text-xs font-bold text-red-500">*</span>
          <span className="text-xs font-bold text-white">Upload hình ảnh</span>
          <button
            type="button"
            onClick={() => setImagePosOpen(true)}
            className="ml-1 text-xs text-[#00b156] hover:underline"
          >
            Xem vị trí hiển thị các ảnh
          </button>
        </div>

        <div className="grid grid-cols-2 divide-x divide-[#1f2937]">
          {/* Mobile banner */}
          <div className="relative group"
            onDragOver={(e) => { e.preventDefault(); setMobileDrag(true); }}
            onDragLeave={() => setMobileDrag(false)}
            onDrop={(e) => { e.preventDefault(); setMobileDrag(false); pick(e.dataTransfer.files?.[0], 'mobile'); }}
          >
            {data.bannerMobilePreview || data.bannerMobileMediaId ? (
              <div className="relative aspect-[720/350] bg-[#0c0f12]">
                <ScopedMediaImage mediaId={data.bannerMobileMediaId} fallbackSrc={data.bannerMobilePreview} alt="Mobile banner" className="w-full h-full object-cover" />
                <button
                  type="button"
                  onClick={(e) => { e.stopPropagation(); onChange({ bannerMobileMediaId: undefined, bannerMobilePreview: undefined }); }}
                  className="absolute top-2 right-2 p-1 rounded-full bg-black/70 text-white hover:bg-black"
                ><X className="h-4 w-4" /></button>
              </div>
            ) : (
              <label htmlFor={mobileInputId} className={`aspect-[720/350] flex cursor-pointer flex-col items-center justify-center gap-2 transition ${mobileDrag ? 'bg-[#00b156]/5' : 'bg-[#0c0f12]'}`}>
                {uploadingType === 'mobile' ? (
                  <Loader2 className="h-8 w-8 animate-spin text-[#00b156]" />
                ) : (
                  <>
                    <div className="flex h-12 w-12 items-center justify-center rounded-xl bg-[#00b156]/10 text-[#00b156]">
                      <UploadCloud className="h-6 w-6" />
                    </div>
                    <p className="text-xs text-center text-[#9ca3af] leading-relaxed max-w-[180px]">
                      Thêm ảnh sự kiện để<br />hiển thị ở các vị trí khác<br />
                      <span className="font-bold text-white">(720x958)</span>
                    </p>
                  </>
                )}
              </label>
            )}
            <input id={mobileInputId} type="file" accept="image/*" className="sr-only"
              onChange={(e) => {
                pick(e.target.files?.[0], 'mobile');
                e.target.value = '';
              }} />
          </div>

          {/* PC banner */}
          <div className="relative group"
            onDragOver={(e) => { e.preventDefault(); setPcDrag(true); }}
            onDragLeave={() => setPcDrag(false)}
            onDrop={(e) => { e.preventDefault(); setPcDrag(false); pick(e.dataTransfer.files?.[0], 'pc'); }}
          >
            {data.bannerPcPreview || data.bannerPcMediaId ? (
              <div className="relative aspect-[720/350] bg-[#0c0f12]">
                <ScopedMediaImage mediaId={data.bannerPcMediaId} fallbackSrc={data.bannerPcPreview} alt="PC banner" className="w-full h-full object-cover" />
                <button
                  type="button"
                  onClick={(e) => { e.stopPropagation(); onChange({ bannerPcMediaId: undefined, bannerPcPreview: undefined }); }}
                  className="absolute top-2 right-2 p-1 rounded-full bg-black/70 text-white hover:bg-black"
                ><X className="h-4 w-4" /></button>
              </div>
            ) : (
              <label htmlFor={pcInputId} className={`aspect-[720/350] flex cursor-pointer flex-col items-center justify-center gap-2 transition ${pcDrag ? 'bg-[#00b156]/5' : 'bg-[#111417]'}`}>
                {uploadingType === 'pc' ? (
                  <Loader2 className="h-8 w-8 animate-spin text-[#00b156]" />
                ) : (
                  <>
                    <div className="flex h-12 w-12 items-center justify-center rounded-xl bg-[#00b156]/10 text-[#00b156]">
                      <UploadCloud className="h-6 w-6" />
                    </div>
                    <p className="text-xs text-center text-[#9ca3af] leading-relaxed max-w-[200px]">
                      Thêm ảnh nền sự kiện<br />
                      <span className="font-bold text-white">(1280x720)</span>
                    </p>
                  </>
                )}
              </label>
            )}
            <input id={pcInputId} type="file" accept="image/*" className="sr-only"
              onChange={(e) => {
                pick(e.target.files?.[0], 'pc');
                e.target.value = '';
              }} />
          </div>
        </div>
      </div>

      {/* ── SECTION: Tên sự kiện ── */}
      <div className="rounded-xl bg-[#14181f] border border-[#1f2937] px-5 py-4 space-y-2.5">
        <label className="block text-xs font-bold text-white">
          Tên sự kiện <span className="text-red-500">*</span>
        </label>
        <input
          type="text"
          maxLength={100}
          value={data.title}
          onChange={(e) => onChange({ title: e.target.value })}
          placeholder="Nhập tên sự kiện..."
          className="w-full rounded-lg border border-[#1f2937] bg-[#0c0f12] px-4 py-3 text-sm text-white outline-none focus:border-[#00b156] transition"
        />
      </div>

      {/* ── SECTION: Hình thức sự kiện ── */}
      <div className="rounded-xl bg-[#14181f] border border-[#1f2937] px-5 py-4 space-y-3">
        <label className="block text-xs font-bold text-white">
          Hình thức sự kiện <span className="text-red-500">*</span>
        </label>
        <div className="flex gap-3">
          {(['Offline', 'Online'] as const).map((m) => (
            <button
              key={m}
              type="button"
              onClick={() => onChange({ mode: m })}
              className={`flex items-center gap-2 px-5 py-2.5 rounded-lg text-xs font-bold border transition ${
                data.mode === m
                  ? 'bg-[#00b156] border-[#00b156] text-white'
                  : 'bg-transparent border-[#1f2937] text-[#9ca3af] hover:border-[#00b156] hover:text-white'
              }`}
            >
              {m === 'Offline' ? <MapPin className="h-4 w-4" /> : <Globe className="h-4 w-4" />}
              {m}
            </button>
          ))}
        </div>

        {data.mode === 'Offline' && (
          <div className="space-y-3 pt-2">
            {onVenueSelect && (
              <div>
                <label htmlFor="saved-venue" className="mb-1.5 block text-[11px] font-bold text-[#9ca3af] uppercase tracking-wider">Địa điểm đã lưu</label>
                <select
                  id="saved-venue"
                  value={selectedVenueId ?? ''}
                  onChange={(e) => onVenueSelect(e.target.value)}
                  className="w-full rounded-lg border border-[#1f2937] bg-[#0c0f12] px-3 py-2.5 text-sm text-white outline-none focus:border-[#00b156] [color-scheme:dark]"
                >
                  <option value="">Tạo địa điểm mới</option>
                  {venues.map((venue) => (
                    <option key={venue.id} value={venue.id}>
                      {venue.name}{venue.province ? ` · ${venue.province}` : ''}
                    </option>
                  ))}
                </select>
                <p className={`mt-1 text-[11px] ${venuesLoadError ? 'text-amber-300' : 'text-muted'}`}>
                  {venuesLoadError ? 'Không tải được địa điểm đã lưu. Thử tải lại trang hoặc tiếp tục tạo địa điểm mới.' : 'Chọn địa điểm cũ để dùng lại sơ đồ ghế đã lưu.'}
                </p>
              </div>
            )}

            {selectedVenueId && (
              <div className="flex flex-col sm:flex-row items-start sm:items-center justify-between gap-3 rounded-lg border border-amber-500/30 bg-amber-500/10 p-3 text-xs text-amber-200">
                <div>
                  <p className="font-semibold">Địa điểm dùng chung (Chỉ đọc)</p>
                  <p className="text-[11px] text-amber-200/80 mt-0.5">
                    Thông tin địa điểm đang ở chế độ chỉ đọc. Thay đổi thông tin địa điểm này sẽ ảnh hưởng tới tất cả các sự kiện dùng cùng địa điểm.
                  </p>
                </div>
                <a
                  href={`/my-events/venues/${selectedVenueId}`}
                  target="_blank"
                  rel="noopener noreferrer"
                  className="shrink-0 rounded-lg border border-amber-400/40 bg-amber-400/20 px-3 py-1.5 text-xs font-bold text-amber-100 hover:bg-amber-400/30 transition"
                >
                  Sửa địa điểm
                </a>
              </div>
            )}

            {venueMapStatus === 'loading' && (
              <div className="flex items-center gap-2 rounded-lg border border-[#1f2937] bg-[#0c0f12] px-3.5 py-2.5 text-xs text-[#9ca3af]">
                <Loader2 className="h-3.5 w-3.5 animate-spin text-[#00b156]" />
                <span>Đang tải sơ đồ mẫu của địa điểm...</span>
              </div>
            )}
            {venueMapStatus === 'empty' && (
              <p className="rounded-lg border border-[#1f2937] bg-[#0c0f12] px-3.5 py-2.5 text-xs text-[#9ca3af]">
                Địa điểm này chưa có sơ đồ mẫu.
              </p>
            )}
            {venueMapStatus === 'forbidden' && (
              <p className="rounded-lg border border-red-500/30 bg-red-500/10 px-3.5 py-2.5 text-xs font-semibold text-red-300">
                Bạn không có quyền truy cập sơ đồ của địa điểm này.
              </p>
            )}
            {venueMapStatus === 'error' && (
              <div className="flex items-center justify-between rounded-lg border border-red-500/30 bg-red-500/10 px-3.5 py-2.5 text-xs text-red-300">
                <span>Lỗi khi tải sơ đồ địa điểm.</span>
                {onRetryVenueMap && (
                  <button
                    type="button"
                    onClick={onRetryVenueMap}
                    className="rounded bg-red-500/20 hover:bg-red-500/30 px-2.5 py-1 text-[11px] font-bold text-red-100 transition"
                  >
                    Thử lại
                  </button>
                )}
              </div>
            )}

            <div>
              <label className="mb-1.5 block text-[11px] font-bold text-[#9ca3af] uppercase tracking-wider">Địa điểm *</label>
              <input
                type="text"
                value={data.venueName}
                readOnly={!!selectedVenueId || readOnly}
                disabled={!!selectedVenueId || readOnly}
                onChange={(e) => onChange({ venueName: e.target.value })}
                placeholder="Tên địa điểm tổ chức..."
                className={`w-full rounded-lg border border-[#1f2937] px-4 py-2.5 text-sm transition outline-none ${
                  selectedVenueId || readOnly
                    ? 'bg-[#181d24] text-[#9ca3af] cursor-not-allowed'
                    : 'bg-[#0c0f12] text-white focus:border-[#00b156]'
                }`}
              />
            </div>
            {/* Keep known locations as suggestions, while allowing every locality to be entered. */}
            <div className="grid grid-cols-1 gap-3 sm:grid-cols-3">
              <div>
                <label htmlFor="venue-province" className="mb-1 block text-xs text-muted">Tỉnh/Thành phố</label>
                <input
                  id="venue-province"
                  list={`${fileInputId}-provinces`}
                  value={data.province}
                  readOnly={!!selectedVenueId || readOnly}
                  disabled={!!selectedVenueId || readOnly}
                  onChange={(e) => onChange({ province: e.target.value })}
                  placeholder="Nhập tỉnh/thành phố"
                  className={`w-full rounded-lg border border-[#1f2937] px-3 py-2.5 text-sm outline-none ${
                    selectedVenueId || readOnly
                      ? 'bg-[#181d24] text-[#9ca3af] cursor-not-allowed'
                      : 'bg-[#0c0f12] text-white focus:border-[#00b156]'
                  }`}
                />
                <datalist id={`${fileInputId}-provinces`}>
                  {Object.keys(LOCATION_DATA).map((province) => <option key={province} value={province} />)}
                </datalist>
              </div>
              <div>
                <label htmlFor="venue-district" className="mb-1 block text-xs text-muted">Quận/Huyện</label>
                <input
                  id="venue-district"
                  list={`${fileInputId}-districts`}
                  value={data.district}
                  readOnly={!!selectedVenueId || readOnly}
                  disabled={!!selectedVenueId || readOnly}
                  onChange={(e) => onChange({ district: e.target.value })}
                  placeholder="Nhập quận/huyện"
                  className={`w-full rounded-lg border border-[#1f2937] px-3 py-2.5 text-sm outline-none ${
                    selectedVenueId || readOnly
                      ? 'bg-[#181d24] text-[#9ca3af] cursor-not-allowed'
                      : 'bg-[#0c0f12] text-white focus:border-[#00b156]'
                  }`}
                />
                <datalist id={`${fileInputId}-districts`}>
                  {availableDistricts.map((district) => <option key={district} value={district} />)}
                </datalist>
              </div>
              <div>
                <label htmlFor="venue-ward" className="mb-1 block text-xs text-muted">Phường/Xã</label>
                <input
                  id="venue-ward"
                  list={`${fileInputId}-wards`}
                  value={data.ward}
                  readOnly={!!selectedVenueId || readOnly}
                  disabled={!!selectedVenueId || readOnly}
                  onChange={(e) => onChange({ ward: e.target.value })}
                  placeholder="Nhập phường/xã"
                  className={`w-full rounded-lg border border-[#1f2937] px-3 py-2.5 text-sm outline-none ${
                    selectedVenueId || readOnly
                      ? 'bg-[#181d24] text-[#9ca3af] cursor-not-allowed'
                      : 'bg-[#0c0f12] text-white focus:border-[#00b156]'
                  }`}
                />
                <datalist id={`${fileInputId}-wards`}>
                  {availableWards.map((ward) => <option key={ward} value={ward} />)}
                </datalist>
              </div>
            </div>
            <input
              type="text"
              value={data.addressDetail}
              readOnly={!!selectedVenueId || readOnly}
              disabled={!!selectedVenueId || readOnly}
              onChange={(e) => onChange({ addressDetail: e.target.value })}
              placeholder="Số nhà, tên đường..."
              className={`w-full rounded-lg border border-[#1f2937] px-3 py-2.5 text-xs transition outline-none ${
                selectedVenueId || readOnly
                  ? 'bg-[#181d24] text-[#9ca3af] cursor-not-allowed'
                  : 'bg-[#0c0f12] text-white focus:border-[#00b156]'
              }`}
            />
          </div>
        )}
      </div>

      {/* ── SECTION: Tiền tệ ── */}
      <div className="rounded-xl bg-[#14181f] border border-[#1f2937] px-5 py-4 space-y-2">
        <label className="block text-xs font-bold text-white" htmlFor="event-currency">
          Tiền tệ giá vé <span className="text-red-500">*</span>
        </label>
        <div className="relative">
          <select
            id="event-currency"
            name="currency"
            value={data.currency}
            disabled={readOnly}
            onChange={(e) => onChange({ currency: e.target.value as SupportedCurrency })}
            className="w-full appearance-none rounded-lg border border-[#1f2937] bg-[#0c0f12] px-4 py-2.5 text-sm text-white outline-none focus:border-[#00b156] transition pr-10 [color-scheme:dark] disabled:opacity-50"
          >
            {CURRENCY_OPTIONS.map((option) => (
              <option key={option.code} value={option.code}>
                {option.code} — {option.label}
              </option>
            ))}
          </select>
          <ChevronDown className="pointer-events-none absolute right-3 top-1/2 -translate-y-1/2 h-4 w-4 text-[#6b7280]" />
        </div>
        <p className="text-[11px] text-muted">
          {readOnly
            ? 'Chỉ sửa được khi sự kiện còn ở bản nháp — giữ nguyên tiền tệ đã chốt cùng đơn hàng và thanh toán.'
            : 'Một sự kiện dùng chung một tiền tệ cho mọi hạng vé. Hệ thống không quy đổi tỷ giá: giá nhập ở bước "Suất diễn & giá vé" là số tiền thật theo loại tiền này.'}
        </p>
      </div>

      {/* ── SECTION: Thể loại ── */}
      <div className="rounded-xl bg-[#14181f] border border-[#1f2937] px-5 py-4 space-y-2">
        <label className="block text-xs font-bold text-white">
          Thể loại <span className="text-red-500">*</span>
        </label>
        <div className="relative">
          <select
            value={data.category}
            onChange={(e) => onChange({ category: e.target.value })}
            className="w-full appearance-none rounded-lg border border-[#1f2937] bg-[#0c0f12] px-4 py-2.5 text-sm text-white outline-none focus:border-[#00b156] transition pr-10 [color-scheme:dark]"
          >
            <option value="">Chọn thể loại sự kiện...</option>
            {EVENT_CATEGORIES.map((c) => <option key={c.slug} value={c.slug}>{c.name}</option>)}
          </select>
          <ChevronDown className="pointer-events-none absolute right-3 top-1/2 -translate-y-1/2 h-4 w-4 text-[#6b7280]" />
        </div>
      </div>

      {/* ── SECTION: Thông tin sự kiện (Tiptap Editor) ── */}
      <div className="rounded-xl bg-[#14181f] border border-[#1f2937] overflow-hidden">
        <div className="px-5 py-3 border-b border-[#1f2937]">
          <label className="text-xs font-bold text-white">Thông tin sự kiện</label>
        </div>

        {editor && (
          <div className="flex flex-wrap items-center gap-1.5 px-4 py-2.5 border-b border-[#1f2937] bg-[#11141a]">
            {/* Paragraph / Format drop-down */}
            <select
              onChange={(e) => {
                const val = e.target.value;
                if (val === 'p') editor.chain().focus().setParagraph().run();
                else if (val === 'h1') editor.chain().focus().toggleHeading({ level: 1 }).run();
                else if (val === 'h2') editor.chain().focus().toggleHeading({ level: 2 }).run();
              }}
              className="bg-[#1c222c] text-xs text-gray-200 border border-[#2d3748] rounded px-2 py-1 outline-none mr-2 [color-scheme:dark]"
            >
              <option value="p">Paragraph</option>
              <option value="h1">Heading 1</option>
              <option value="h2">Heading 2</option>
            </select>

            <div className="h-4 w-[1px] bg-[#2d3748] mx-1" />

            {/* Color pickers */}
            <div className="flex items-center gap-1 mr-2">
              {COLOR_OPTIONS.map((c) => (
                <button
                  key={c}
                  type="button"
                  onClick={() => editor.chain().focus().setColor(c).run()}
                  className="w-4 h-4 rounded-full border border-gray-600 transition hover:scale-110"
                  style={{ backgroundColor: c }}
                />
              ))}
            </div>

            <div className="h-4 w-[1px] bg-[#2d3748] mx-1" />

            {/* Formatting buttons */}
            <button
              type="button"
              onClick={() => editor.chain().focus().toggleBold().run()}
              className={`p-1.5 rounded hover:bg-[#252d3a] ${editor.isActive('bold') ? 'text-[#00b156] bg-[#252d3a]' : 'text-gray-400'}`}
            >
              <BoldIcon className="w-4 h-4" />
            </button>
            <button
              type="button"
              onClick={() => editor.chain().focus().toggleItalic().run()}
              className={`p-1.5 rounded hover:bg-[#252d3a] ${editor.isActive('italic') ? 'text-[#00b156] bg-[#252d3a]' : 'text-gray-400'}`}
            >
              <ItalicIcon className="w-4 h-4" />
            </button>
            <button
              type="button"
              onClick={() => editor.chain().focus().toggleUnderline().run()}
              className={`p-1.5 rounded hover:bg-[#252d3a] ${editor.isActive('underline') ? 'text-[#00b156] bg-[#252d3a]' : 'text-gray-400'}`}
            >
              <UnderlineIcon className="w-4 h-4" />
            </button>

            <div className="h-4 w-[1px] bg-[#2d3748] mx-1" />

            {/* Alignment */}
            <button
              type="button"
              onClick={() => editor.chain().focus().setTextAlign('left').run()}
              className={`p-1.5 rounded hover:bg-[#252d3a] ${editor.isActive({ textAlign: 'left' }) ? 'text-[#00b156] bg-[#252d3a]' : 'text-gray-400'}`}
            >
              <AlignLeft className="w-4 h-4" />
            </button>
            <button
              type="button"
              onClick={() => editor.chain().focus().setTextAlign('center').run()}
              className={`p-1.5 rounded hover:bg-[#252d3a] ${editor.isActive({ textAlign: 'center' }) ? 'text-[#00b156] bg-[#252d3a]' : 'text-gray-400'}`}
            >
              <AlignCenter className="w-4 h-4" />
            </button>
            <button
              type="button"
              onClick={() => editor.chain().focus().setTextAlign('right').run()}
              className={`p-1.5 rounded hover:bg-[#252d3a] ${editor.isActive({ textAlign: 'right' }) ? 'text-[#00b156] bg-[#252d3a]' : 'text-gray-400'}`}
            >
              <AlignRight className="w-4 h-4" />
            </button>
            <button
              type="button"
              onClick={() => editor.chain().focus().setTextAlign('justify').run()}
              className={`p-1.5 rounded hover:bg-[#252d3a] ${editor.isActive({ textAlign: 'justify' }) ? 'text-[#00b156] bg-[#252d3a]' : 'text-gray-400'}`}
            >
              <AlignJustify className="w-4 h-4" />
            </button>

            <div className="h-4 w-[1px] bg-[#2d3748] mx-1" />

            {/* Lists */}
            <button
              type="button"
              onClick={() => editor.chain().focus().toggleBulletList().run()}
              className={`p-1.5 rounded hover:bg-[#252d3a] ${editor.isActive('bulletList') ? 'text-[#00b156] bg-[#252d3a]' : 'text-gray-400'}`}
            >
              <List className="w-4 h-4" />
            </button>
            <button
              type="button"
              onClick={() => editor.chain().focus().toggleOrderedList().run()}
              className={`p-1.5 rounded hover:bg-[#252d3a] ${editor.isActive('orderedList') ? 'text-[#00b156] bg-[#252d3a]' : 'text-gray-400'}`}
            >
              <ListOrdered className="w-4 h-4" />
            </button>

            <div className="h-4 w-[1px] bg-[#2d3748] mx-1" />

            {/* Media inserts */}
            <button type="button" className="p-1.5 rounded hover:bg-[#252d3a] text-gray-400">
              <ImageIcon className="w-4 h-4" />
            </button>
            <button type="button" className="p-1.5 rounded hover:bg-[#252d3a] text-gray-400">
              <Video className="w-4 h-4" />
            </button>
          </div>
        )}

        <div className="bg-[#0c0f12] overflow-y-auto max-h-[500px]">
          <SafeEditorContent editor={editor} />        
        </div>
      </div>

      {/* ── SECTION: Thông tin ban tổ chức ── */}
      <div className="rounded-xl bg-[#14181f] border border-[#1f2937] px-5 py-4 space-y-3">
        <label className="block text-xs font-bold text-white">
          Thông tin Ban tổ chức <span className="text-red-500">*</span>
        </label>

        <div className="flex gap-4 items-stretch">
          <label
            htmlFor={logoInputId}
            className="flex-shrink-0 w-28 rounded-xl border-2 border-dashed border-[#1f2937] bg-[#0c0f12] flex flex-col items-center justify-center cursor-pointer hover:border-[#00b156]/50 transition"
          >
            {data.organizerLogoPreview || data.organizerLogoMediaId ? (
              <ScopedMediaImage mediaId={data.organizerLogoMediaId} fallbackSrc={data.organizerLogoPreview} alt="Logo" className="h-full w-full rounded-xl object-cover" />
            ) : uploadingType === 'logo' ? (
              <Loader2 className="h-5 w-5 animate-spin text-[#00b156]" />
            ) : (
              <>
                <UploadCloud className="h-5 w-5 text-[#4b5563]" />
                <span className="text-[9px] text-[#6b7280] mt-1">Logo</span>
              </>
            )}
          </label>
          <input id={logoInputId} type="file" accept="image/*" className="sr-only"
            onChange={(e) => {
              pick(e.target.files?.[0], 'logo');
              e.target.value = '';
            }} />

          <div className="flex-1 space-y-2.5">
            <input
              type="text"
              value={data.organizerName}
              onChange={(e) => onChange({ organizerName: e.target.value })}
              placeholder="Tên ban tổ chức *"
              className="w-full rounded-lg border border-[#1f2937] bg-[#0c0f12] px-4 py-2.5 text-sm text-white outline-none focus:border-[#00b156] transition"
            />
            <div className="relative">
              <textarea
                rows={3}
                maxLength={500}
                value={data.organizerInfo}
                onChange={(e) => onChange({ organizerInfo: e.target.value })}
                placeholder="Thông tin ban tổ chức (giới thiệu ngắn về đơn vị tổ chức)..."
                className="w-full resize-none rounded-lg border border-[#1f2937] bg-[#0c0f12] px-4 py-2.5 text-sm text-white outline-none focus:border-[#00b156] transition"
              />
              <span className="absolute bottom-2 right-3 text-[10px] text-[#4b5563]">
                {data.organizerInfo.length}/500
              </span>
            </div>
          </div>
        </div>
      </div>

      {/* ── Modal hướng dẫn vị trí ảnh ── */}
      <ImagePositionModal open={imagePosOpen} onClose={() => setImagePosOpen(false)} />
    </fieldset>
  );
}
