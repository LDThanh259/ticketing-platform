import { useEffect, useId, useRef, useState } from 'react';
import { DEFAULT_EVENT_TIME_ZONE, EVENT_TIME_ZONE_OPTIONS } from '../shared/eventTime';
import { X } from 'lucide-react';
import { OcButton } from './ui';
import { catalogApi, type CreateVenueRequest, type VenueDto } from '../shared/catalogApi';

export default function CreateVenueModal({
  onClose,
  onSuccess,
}: {
  onClose: () => void;
  onSuccess: (venue: VenueDto) => void;
}) {
  const dialogRef = useRef<HTMLDialogElement>(null);
  const mountedRef = useRef(false);
  const clientIdRef = useRef(crypto.randomUUID());
  const formId = useId();
  useEffect(() => {
    mountedRef.current = true;
    const dialog = dialogRef.current;
    dialog?.showModal();
    return () => {
      mountedRef.current = false;
      dialog?.close();
    };
  }, []);
  const [name, setName] = useState('');
  const [province, setProvince] = useState('');
  const [district, setDistrict] = useState('');
  const [ward, setWard] = useState('');
  const [addressDetail, setAddressDetail] = useState('');
  const [timeZone, setTimeZone] = useState(DEFAULT_EVENT_TIME_ZONE);
  const [submitting, setSubmitting] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    const trimmedName = name.trim();
    if (!trimmedName) {
      setError('Vui lòng nhập tên địa điểm.');
      return;
    }
    setError(null);
    setSubmitting(true);
    try {
      const payload: CreateVenueRequest = {
        clientId: clientIdRef.current,
        name: trimmedName,
        province: province.trim() || undefined,
        district: district.trim() || undefined,
        ward: ward.trim() || undefined,
        addressDetail: addressDetail.trim() || undefined,
        timeZone,
      };
      const created = await catalogApi.createVenue(payload);
      if (!mountedRef.current) return;
      onSuccess(created);
    } catch (err) {
      if (mountedRef.current)
        setError(err instanceof Error ? err.message : 'Tạo địa điểm thất bại.');
    } finally {
      if (mountedRef.current) setSubmitting(false);
    }
  };

  return (
    <dialog
      ref={dialogRef}
      aria-labelledby={`${formId}-title`}
      onCancel={(event) => {
        event.preventDefault();
        if (!submitting) onClose();
      }}
      onClick={(event) => {
        if (event.target === event.currentTarget && !submitting) onClose();
      }}
      className="oc m-auto max-h-[90dvh] w-11/12 max-w-[520px] overflow-y-auto rounded-2xl border border-[var(--tbx-border)] bg-[var(--tbx-surface)] p-0 text-[var(--tbx-ink)] shadow-2xl backdrop:bg-black/65"
    >
      <div className="flex items-start justify-between gap-4 px-6 pb-2 pt-5">
        <div>
          <h3 id={`${formId}-title`} className="text-lg font-medium text-[var(--tbx-ink)]">Tạo địa điểm mới</h3>
          <p className="mt-0.5 text-[13px] text-[var(--tbx-muted)]">Dùng lại cho mọi sự kiện của tổ chức</p>
        </div>
        <button
          type="button"
          aria-label="Đóng popup tạo địa điểm"
          onClick={onClose}
          disabled={submitting}
          className="-mr-2 grid h-9 w-9 place-items-center rounded-lg text-[var(--tbx-muted)] transition hover:bg-[var(--tbx-surface-elevated)] hover:text-[var(--tbx-ink)]"
        >
          <X className="h-[18px] w-[18px]" />
        </button>
      </div>

      <form onSubmit={handleSubmit} className="space-y-3.5 px-6 pb-0 pt-3">
        {error && (
          <div
            role="alert"
            className="rounded-lg border border-[var(--tbx-border)] p-3 text-[13px] text-[var(--tbx-danger)]"
          >
            {error}
          </div>
        )}

        <div>
          <label htmlFor={`${formId}-name`} className="block text-[13px] font-medium text-[var(--tbx-text-secondary)]">
            Tên địa điểm <span aria-hidden="true">*</span>
          </label>
          <input
            id={`${formId}-name`}
            autoFocus
            type="text"
            value={name}
            onChange={(e) => setName(e.target.value)}
            placeholder="Nhà thi đấu, Sân vận động, Trung tâm hội nghị..."
            disabled={submitting}
            className="mt-1.5 h-10 w-full rounded-lg border border-[var(--tbx-border)] bg-[var(--tbx-surface-elevated)] px-3 text-sm text-[var(--tbx-ink)] placeholder:text-[var(--tbx-muted)] outline-none transition focus:border-[var(--tbx-accent)] disabled:opacity-60"
            required
          />
        </div>

        <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
          <div>
            <label
              htmlFor={`${formId}-province`}
              className="block text-[13px] font-medium text-[var(--tbx-text-secondary)]"
            >
              Tỉnh / Thành phố
            </label>
            <input
              id={`${formId}-province`}
              type="text"
              value={province}
              onChange={(e) => setProvince(e.target.value)}
              placeholder="Hà Nội, TP.HCM..."
              disabled={submitting}
              className="mt-1.5 h-10 w-full rounded-lg border border-[var(--tbx-border)] bg-[var(--tbx-surface-elevated)] px-3 text-sm text-[var(--tbx-ink)] placeholder:text-[var(--tbx-muted)] outline-none transition focus:border-[var(--tbx-accent)] disabled:opacity-60"
            />
          </div>
          <div>
            <label
              htmlFor={`${formId}-district`}
              className="block text-[13px] font-medium text-[var(--tbx-text-secondary)]"
            >
              Quận / Huyện
            </label>
            <input
              id={`${formId}-district`}
              type="text"
              value={district}
              onChange={(e) => setDistrict(e.target.value)}
              placeholder="Quận 1, Ba Đình..."
              disabled={submitting}
              className="mt-1.5 h-10 w-full rounded-lg border border-[var(--tbx-border)] bg-[var(--tbx-surface-elevated)] px-3 text-sm text-[var(--tbx-ink)] placeholder:text-[var(--tbx-muted)] outline-none transition focus:border-[var(--tbx-accent)] disabled:opacity-60"
            />
          </div>
        </div>

        <div>
          <label htmlFor={`${formId}-ward`} className="block text-[13px] font-medium text-[var(--tbx-text-secondary)]">
            Phường / Xã
          </label>
          <input
            id={`${formId}-ward`}
            type="text"
            value={ward}
            onChange={(e) => setWard(e.target.value)}
            placeholder="Phường Bến Nghé, Điện Biên..."
            disabled={submitting}
            className="mt-1.5 h-10 w-full rounded-lg border border-[var(--tbx-border)] bg-[var(--tbx-surface-elevated)] px-3 text-sm text-[var(--tbx-ink)] placeholder:text-[var(--tbx-muted)] outline-none transition focus:border-[var(--tbx-accent)] disabled:opacity-60"
          />
        </div>

        <div>
          <label
            htmlFor={`${formId}-address`}
            className="block text-[13px] font-medium text-[var(--tbx-text-secondary)]"
          >
            Địa chỉ chi tiết
          </label>
          <input
            id={`${formId}-address`}
            type="text"
            value={addressDetail}
            onChange={(e) => setAddressDetail(e.target.value)}
            placeholder="Số nhà, tên đường, khu vực..."
            disabled={submitting}
            className="mt-1.5 h-10 w-full rounded-lg border border-[var(--tbx-border)] bg-[var(--tbx-surface-elevated)] px-3 text-sm text-[var(--tbx-ink)] placeholder:text-[var(--tbx-muted)] outline-none transition focus:border-[var(--tbx-accent)] disabled:opacity-60"
          />
        </div>

        <div>
          <label htmlFor={`${formId}-timezone`} className="block text-[13px] font-medium text-[var(--tbx-text-secondary)]">
            Múi giờ
          </label>
          <select
            id={`${formId}-timezone`}
            value={timeZone}
            onChange={(e) => setTimeZone(e.target.value)}
            disabled={submitting}
            className="mt-1.5 h-10 w-full rounded-lg border border-[var(--tbx-border)] bg-[var(--tbx-surface-elevated)] px-3 text-sm text-[var(--tbx-ink)] outline-none transition focus:border-[var(--tbx-accent)] disabled:opacity-60"
          >
            {EVENT_TIME_ZONE_OPTIONS.map((option) => <option key={option.value} value={option.value}>{option.label}</option>)}
          </select>
          <p className="mt-1 text-xs text-[var(--tbx-muted)]">Sự kiện mới tại đây hiển thị giờ theo múi giờ này.</p>
        </div>

        <div className="-mx-6 mt-5 flex items-center justify-end gap-2 border-t border-[var(--tbx-border)] px-6 py-4">
          <OcButton variant="ghost" onClick={onClose} disabled={submitting}>Hủy</OcButton>
          <OcButton type="submit" variant="primary" disabled={submitting || !name.trim()}>
            {submitting ? 'Đang tạo...' : 'Tạo địa điểm'}
          </OcButton>
        </div>
      </form>
    </dialog>
  );
}
