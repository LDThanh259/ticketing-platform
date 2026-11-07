import { useEffect, useId, useRef, useState } from 'react';
import { X } from 'lucide-react';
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
      className="m-auto max-h-[90dvh] w-11/12 max-w-md overflow-y-auto rounded-xl border border-[#1f2937] bg-[#14181f] p-0 text-white shadow-2xl backdrop:bg-black/60 backdrop:backdrop-blur-sm"
    >
      <div className="flex items-center justify-between border-b border-[#1f2937] px-5 py-4">
        <h3 id={`${formId}-title`} className="text-base font-bold text-white">
          Tạo địa điểm mới
        </h3>
        <button
          type="button"
          aria-label="Đóng popup tạo địa điểm"
          onClick={onClose}
          disabled={submitting}
          className="grid min-h-11 min-w-11 place-items-center text-[#9ca3af] transition hover:text-white"
        >
          <X className="h-5 w-5" />
        </button>
      </div>

      <form onSubmit={handleSubmit} className="p-5 space-y-4">
        {error && (
          <div
            role="alert"
            className="rounded-lg border border-red-500/30 bg-red-500/10 p-3 text-xs text-red-200"
          >
            {error}
          </div>
        )}

        <div>
          <label htmlFor={`${formId}-name`} className="block text-xs font-semibold text-[#9ca3af]">
            Tên địa điểm <span className="text-red-400">*</span>
          </label>
          <input
            id={`${formId}-name`}
            autoFocus
            type="text"
            value={name}
            onChange={(e) => setName(e.target.value)}
            placeholder="Nhà thi đấu, Sân vận động, Trung tâm hội nghị..."
            disabled={submitting}
            className="mt-1.5 w-full rounded-lg border border-[#1f2937] bg-[#0c0f12] px-3 py-2 text-xs text-white placeholder-[#6b7280] outline-none transition focus:border-[#22c55e]"
            required
          />
        </div>

        <div className="grid grid-cols-2 gap-3">
          <div>
            <label
              htmlFor={`${formId}-province`}
              className="block text-xs font-semibold text-[#9ca3af]"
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
              className="mt-1.5 w-full rounded-lg border border-[#1f2937] bg-[#0c0f12] px-3 py-2 text-xs text-white placeholder-[#6b7280] outline-none transition focus:border-[#22c55e]"
            />
          </div>
          <div>
            <label
              htmlFor={`${formId}-district`}
              className="block text-xs font-semibold text-[#9ca3af]"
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
              className="mt-1.5 w-full rounded-lg border border-[#1f2937] bg-[#0c0f12] px-3 py-2 text-xs text-white placeholder-[#6b7280] outline-none transition focus:border-[#22c55e]"
            />
          </div>
        </div>

        <div>
          <label htmlFor={`${formId}-ward`} className="block text-xs font-semibold text-[#9ca3af]">
            Phường / Xã
          </label>
          <input
            id={`${formId}-ward`}
            type="text"
            value={ward}
            onChange={(e) => setWard(e.target.value)}
            placeholder="Phường Bến Nghé, Điện Biên..."
            disabled={submitting}
            className="mt-1.5 w-full rounded-lg border border-[#1f2937] bg-[#0c0f12] px-3 py-2 text-xs text-white placeholder-[#6b7280] outline-none transition focus:border-[#22c55e]"
          />
        </div>

        <div>
          <label
            htmlFor={`${formId}-address`}
            className="block text-xs font-semibold text-[#9ca3af]"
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
            className="mt-1.5 w-full rounded-lg border border-[#1f2937] bg-[#0c0f12] px-3 py-2 text-xs text-white placeholder-[#6b7280] outline-none transition focus:border-[#22c55e]"
          />
        </div>

        <div className="flex items-center justify-end gap-2 border-t border-[#1f2937] pt-4">
          <button
            type="button"
            onClick={onClose}
            disabled={submitting}
            className="min-h-11 rounded-lg border border-[#1f2937] px-4 py-2 text-xs font-semibold text-[#9ca3af] transition hover:bg-[#1f2937] hover:text-white"
          >
            Hủy
          </button>
          <button
            type="submit"
            disabled={submitting || !name.trim()}
            className="min-h-11 rounded-lg bg-[#22c55e] px-4 py-2 text-xs font-bold text-black transition hover:brightness-110 disabled:opacity-50"
          >
            {submitting ? 'Đang tạo...' : 'Tạo địa điểm'}
          </button>
        </div>
      </form>
    </dialog>
  );
}
