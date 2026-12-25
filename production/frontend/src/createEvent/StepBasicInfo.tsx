import { lazy, Suspense, useId, useState } from 'react';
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
  Image as ImageIcon,
  Building2,
  CircleCheck,
  Music2,
  Repeat2,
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
  onCreateVenue?: () => void;
  onVenueSelect?: (venueId: string) => void;
  venueMapStatus?: 'idle' | 'loading' | 'empty' | 'forbidden' | 'error';
  onRetryVenueMap?: () => void;
  issue?: { id: string; message: string };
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

const EventDescription = lazy(() => import('./EventDescription'));

export default function StepBasicInfo({
  data,
  onChange,
  onUpload,
  uploadingType,
  venues = [],
  venuesLoadError = false,
  selectedVenueId,
  onCreateVenue,
  onVenueSelect,
  venueMapStatus = 'idle',
  onRetryVenueMap,
  issue,
  readOnly = false,
}: StepBasicInfoProps) {
  const venueReadOnly = readOnly || !selectedVenueId;
  const fileInputId = useId();
  const logoInputId = `${fileInputId}-logo`;
  const [mobileDrag, setMobileDrag] = useState(false);
  const [pcDrag, setPcDrag] = useState(false);
  const [imagePosOpen, setImagePosOpen] = useState(false);

  const pick = (file: File | undefined, type: 'pc' | 'mobile' | 'logo') => {
    if (!file || uploadingType || readOnly) return;
    void onUpload(file, type);
  };

  const availableDistricts =
    data.province && LOCATION_DATA[data.province]
      ? Object.keys(LOCATION_DATA[data.province].districts)
      : [];

  const availableWards =
    data.province && data.district && LOCATION_DATA[data.province]?.districts[data.district]
      ? LOCATION_DATA[data.province].districts[data.district]
      : [];

  const [editingVenue, setEditingVenue] = useState(!selectedVenueId);
  const error = (id: string) =>
    issue?.id === id ? (
      <p id="event-field-error" className="ew-error" role="alert">
        {issue.message}
      </p>
    ) : null;
  const invalid = (id: string) =>
    issue?.id === id
      ? ({ 'aria-invalid': true, 'aria-describedby': 'event-field-error' } as const)
      : {};
  const cover = (type: 'pc' | 'mobile') => {
    const pc = type === 'pc';
    const title = pc ? 'Ảnh bìa ngang' : 'Áp phích dọc';
    const dimensions = pc ? '1280 × 720 px' : '720 × 958 px';
    const inputId = pc ? 'event-cover' : 'event-poster';
    const mediaId = pc ? data.bannerPcMediaId : data.bannerMobileMediaId;
    const preview = pc ? data.bannerPcPreview : data.bannerMobilePreview;
    const loading = uploadingType === type;
    const setDrag = pc ? setPcDrag : setMobileDrag;
    return (
      <div className={pc ? 'ew-cover' : 'ew-poster'}>
        <div
          className="ew-cover-art"
          data-drag={pc ? pcDrag : mobileDrag}
          onDragOver={(e) => {
            e.preventDefault();
            setDrag(true);
          }}
          onDragLeave={() => setDrag(false)}
          onDrop={(e) => {
            e.preventDefault();
            setDrag(false);
            if (!readOnly && !uploadingType) pick(e.dataTransfer.files[0], type);
          }}
        >
          {preview || mediaId ? (
            <button
              type="button"
              aria-label={'Xem vị trí ' + title.toLowerCase()}
              onClick={() => setImagePosOpen(true)}
            >
              <ScopedMediaImage
                mediaId={mediaId}
                fallbackSrc={preview}
                alt={pc ? 'PC banner' : 'Mobile banner'}
              />
            </button>
          ) : (
            <label htmlFor={inputId}>
              <ImageIcon size={26} />
              {pc && (
                <>
                  <small>{dimensions}</small>
                  <span className="ew-btn">Chọn ảnh bìa</span>
                </>
              )}
            </label>
          )}
          <input
            type="file"
            className="sr-only"
            accept="image/*"
            name={type}
            aria-label={title}
            id={inputId}
            disabled={Boolean(uploadingType)}
            required={pc && !mediaId}
            {...invalid(inputId)}
            onChange={(e) => {
              pick(e.target.files?.[0], type);
              e.target.value = '';
            }}
          />
        </div>
        <div className="ew-cover-label">
          <div>
            <strong>{title}</strong>
            <small>
              {dimensions}
              {!pc && ' · Tùy chọn'}
            </small>
          </div>
          <div className="ew-tools">
            {loading ? (
              <Loader2 className="animate-spin" size={18} />
            ) : (
              <>
                <label htmlFor={inputId}>
                  <ImageIcon size={16} />
                  {mediaId || preview ? 'Đổi ảnh' : 'Chọn ảnh'}
                </label>
                {(mediaId || preview) && (
                  <button
                    type="button"
                    aria-label={'Gỡ ' + title.toLowerCase()}
                    disabled={Boolean(uploadingType)}
                    onClick={() =>
                      onChange(
                        pc
                          ? { bannerPcMediaId: undefined, bannerPcPreview: undefined }
                          : { bannerMobileMediaId: undefined, bannerMobilePreview: undefined }
                      )
                    }
                  >
                    <X size={15} />
                  </button>
                )}
              </>
            )}
          </div>
        </div>
        {error(inputId)}
        {preview && !mediaId && !loading && !error(inputId) && (
          <p className="ew-error">Ảnh chưa tải lên thành công. Vui lòng chọn lại.</p>
        )}
      </div>
    );
  };
  return (
    <>
      <div className="ew-heading">
        <div>
          <h1>Thông tin sự kiện</h1>
          <p>Kiểm tra tên, địa điểm và hình ảnh mà người mua vé sẽ thấy.</p>
        </div>
      </div>
      <fieldset disabled={readOnly} className="ew-columns ew-basic">
        <legend className="sr-only">Thông tin sự kiện</legend>
        <section className="ew-general ew-stack">
          <h2>Thông tin cơ bản</h2>
          <label className="ew-field">
            Tên sự kiện
            <input
              id="event-title"
              name="title"
              maxLength={100}
              required
              {...invalid('event-title')}
              value={data.title}
              onChange={(e) => onChange({ title: e.target.value })}
              placeholder="Nhập tên sự kiện..."
            />
          </label>
          {error('event-title')}
          <div className="ew-selects">
            <label className="ew-field">
              Thể loại
              <span className="ew-input-icon">
                <Music2 size={17} />
                <select
                  id="event-category"
                  name="category"
                  value={data.category}
                  onChange={(e) => onChange({ category: e.target.value })}
                >
                  <option value="">Chọn thể loại</option>
                  {EVENT_CATEGORIES.map((c) => (
                    <option key={c.slug} value={c.slug}>
                      {c.name}
                    </option>
                  ))}
                </select>
              </span>
            </label>
            <label className="ew-field">
              Hình thức
              <span className="ew-input-icon">
                {data.mode === 'Offline' ? <MapPin size={17} /> : <Globe size={17} />}
                <select
                  name="mode"
                  value={data.mode}
                  onChange={(e) => onChange({ mode: e.target.value as BasicInfoData['mode'] })}
                >
                  <option value="Offline">Trực tiếp</option>
                  <option value="Online">Trực tuyến</option>
                </select>
              </span>
            </label>
            <label className="ew-field">
              Tiền tệ<span className="sr-only"> giá vé</span>
              <select
                id="event-currency"
                name="currency"
                value={data.currency}
                disabled={readOnly}
                onChange={(e) => onChange({ currency: e.target.value as SupportedCurrency })}
              >
                {CURRENCY_OPTIONS.map((option) => (
                  <option key={option.code} value={option.code}>
                    {option.code}
                  </option>
                ))}
              </select>
            </label>
          </div>
          {readOnly && <p>Chỉ sửa được khi sự kiện còn ở bản nháp.</p>}
          <div>
            <p className="ew-caption">Giới thiệu sự kiện</p>
            <Suspense fallback={<div className="ew-editor" aria-busy="true" />}>
              <EventDescription
                html={data.description}
                readOnly={readOnly}
                onChange={(description) => onChange({ description })}
              />
            </Suspense>
          </div>
        </section>
        <aside className="ew-media ew-stack">
          <h2>Hình ảnh sự kiện</h2>
          {cover('pc')}
          {cover('mobile')}
          {data.bannerPcMediaId ? (
            <p className="ew-hint ew-success">
              <CircleCheck size={16} />
              {data.bannerMobileMediaId ? 'Đã tải lên cả hai ảnh.' : 'Đã tải ảnh bìa ngang.'} Bấm
              vào ảnh để kiểm tra phần hiển thị.
            </p>
          ) : (
            <p className="ew-hint">Cần ảnh bìa ngang để lưu nháp. Mỗi ảnh tối đa 10 MB.</p>
          )}
        </aside>
        <div className="ew-more">
          {data.mode === 'Offline' && (
            <section className="ew-stack ew-venue">
              <div className="ew-row">
                <h2>Địa điểm</h2>
                {selectedVenueId && (
                  <button
                    className="ew-link"
                    type="button"
                    aria-expanded={editingVenue}
                    onClick={() => setEditingVenue(!editingVenue)}
                  >
                    <Repeat2 size={16} />
                    {editingVenue ? 'Thu gọn' : 'Đổi địa điểm'}
                  </button>
                )}
              </div>
              {selectedVenueId && !editingVenue && (
                <div className="ew-location">
                  <MapPin size={21} />
                  <div>
                    <strong>{data.venueName}</strong>
                    <p>
                      {[data.addressDetail, data.ward, data.district, data.province]
                        .filter(Boolean)
                        .join(', ')}
                    </p>
                  </div>
                </div>
              )}
              <div hidden={Boolean(selectedVenueId) && !editingVenue} className="ew-venue-fields">
                {onVenueSelect && (
                  <div>
                    <label htmlFor="saved-venue" className="ew-caption">
                      Địa điểm đã lưu
                    </label>
                    <div className="ew-tools">
                      <select
                        id="saved-venue"
                        name="venueId"
                        required
                        {...invalid('saved-venue')}
                        value={selectedVenueId ?? ''}
                        onChange={(e) => onVenueSelect(e.target.value)}
                        disabled={readOnly}
                      >
                        <option value="" disabled>
                          Chọn địa điểm đã lưu
                        </option>
                        {venues.map((venue) => (
                          <option key={venue.id} value={venue.id}>
                            {venue.name}
                            {venue.province ? ' · ' + venue.province : ''}
                          </option>
                        ))}
                      </select>
                      <button
                        type="button"
                        onClick={onCreateVenue}
                        disabled={readOnly}
                        className="ew-btn"
                      >
                        Tạo mới
                      </button>
                    </div>
                    {venuesLoadError && (
                      <p className="ew-warn">
                        Không tải được địa điểm đã lưu. Thử tải lại trang hoặc bấm “Tạo mới”.
                      </p>
                    )}
                    {error('saved-venue')}
                  </div>
                )}
                {venueMapStatus === 'loading' && <p>Đang tải sơ đồ mẫu của địa điểm…</p>}
                {venueMapStatus === 'empty' && <p>Địa điểm này chưa có sơ đồ mẫu.</p>}
                {venueMapStatus === 'forbidden' && (
                  <p className="ew-warn">Bạn không có quyền truy cập sơ đồ của địa điểm này.</p>
                )}
                {venueMapStatus === 'error' && (
                  <p className="ew-error">
                    Lỗi khi tải sơ đồ địa điểm.{' '}
                    <button type="button" onClick={onRetryVenueMap}>
                      Thử lại
                    </button>
                  </p>
                )}
                <label className="ew-field">
                  Tên địa điểm
                  <input
                    id="venue-name"
                    name="venueName"
                    value={data.venueName}
                    disabled={venueReadOnly}
                    readOnly={venueReadOnly}
                    {...invalid('venue-name')}
                    onChange={(e) => onChange({ venueName: e.target.value })}
                    placeholder="Tên địa điểm tổ chức..."
                  />
                </label>
                {error('venue-name')}
                <div className="ew-locality">
                  {(
                    [
                      ['province', 'Tỉnh/Thành phố', Object.keys(LOCATION_DATA)],
                      ['district', 'Quận/Huyện', availableDistricts],
                      ['ward', 'Phường/Xã', availableWards],
                    ] as const
                  ).map(([key, label, options]) => (
                    <label className="ew-field" key={key}>
                      {label}
                      <input
                        id={'venue-' + key}
                        name={key}
                        value={data[key]}
                        list={fileInputId + key}
                        disabled={venueReadOnly}
                        readOnly={venueReadOnly}
                        placeholder={'Nhập ' + label.toLowerCase()}
                        onChange={(e) => onChange({ [key]: e.target.value })}
                      />
                      <datalist id={fileInputId + key}>
                        {options.map((option) => (
                          <option key={option} value={option} />
                        ))}
                      </datalist>
                    </label>
                  ))}
                </div>
                <label className="ew-field">
                  Địa chỉ
                  <input
                    name="addressDetail"
                    value={data.addressDetail}
                    readOnly={venueReadOnly}
                    disabled={venueReadOnly}
                    onChange={(e) => onChange({ addressDetail: e.target.value })}
                    placeholder="Số nhà, tên đường..."
                  />
                </label>
              </div>
            </section>
          )}
          <details className="ew-org">
            <summary>
              <Building2 size={19} />
              Thông tin ban tổ chức{' '}
              <span className={data.organizerName ? '' : 'ew-warn'}>
                {data.organizerName || 'Chưa nhập tên hiển thị'}
              </span>
              <ChevronDown size={16} />
            </summary>
            <div className="ew-tools">
              <label htmlFor={logoInputId} className="ew-logo">
                {data.organizerLogoPreview || data.organizerLogoMediaId ? (
                  <ScopedMediaImage
                    mediaId={data.organizerLogoMediaId}
                    fallbackSrc={data.organizerLogoPreview}
                    alt="Logo"
                  />
                ) : (
                  <>
                    <UploadCloud size={18} />
                    Logo
                  </>
                )}
                <input
                  id={logoInputId}
                  aria-label="Logo ban tổ chức"
                  type="file"
                  accept="image/*"
                  className="sr-only"
                  disabled={Boolean(uploadingType)}
                  onChange={(e) => {
                    pick(e.target.files?.[0], 'logo');
                    e.target.value = '';
                  }}
                />
              </label>
              <div className="ew-stack">
                <label className="ew-field">
                  Tên ban tổ chức
                  <input
                    id="organizer-name"
                    name="organizerName"
                    value={data.organizerName}
                    onChange={(e) => onChange({ organizerName: e.target.value })}
                    placeholder="Tên hiển thị"
                  />
                </label>
                <label className="ew-field">
                  Giới thiệu ban tổ chức
                  <textarea
                    rows={3}
                    name="organizerInfo"
                    maxLength={500}
                    value={data.organizerInfo}
                    onChange={(e) => onChange({ organizerInfo: e.target.value })}
                  />
                </label>
                <small>{data.organizerInfo.length}/500</small>
              </div>
            </div>
          </details>
        </div>
        <ImagePositionModal open={imagePosOpen} onClose={() => setImagePosOpen(false)} />
      </fieldset>
    </>
  );
}
