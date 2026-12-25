import { useId, useState } from 'react';
import { Check, ChevronDown, CircleAlert, Info, Ticket, X } from 'lucide-react';
import { isGaMode, TicketSalesMode } from '../shared/catalogApi';
import type { MapSectionDto } from '../shared/mapApi';
import { DEFAULT_CURRENCY, minorUnitDigits } from '../shared/money';
import ScopedMediaImage from '../shared/ScopedMediaImage';
import { ScheduleDialog } from './StepScheduleDialog';
import {
  dateText,
  kindLabels,
  localTime,
  showTime,
  ticketKind,
  timeZoneLabel,
  type ShowData,
  type StepScheduleProps,
  type TicketTypeData,
} from './schedule';

type Field =
  'name' | 'price' | 'capacity' | 'minPerOrder' | 'maxPerOrder' | 'saleStartAt' | 'saleEndAt';
type Issues = Partial<Record<Field, string>>;

function validate(form: TicketTypeData, digits: number): Issues {
  const issues: Issues = {};
  const { name, price, capacity, minPerOrder, maxPerOrder, saleStartAt, saleEndAt } = form;
  if (!name.trim()) issues.name = 'Nhập tên hạng vé.';
  if (!Number.isFinite(price) || price < 0) issues.price = 'Nhập giá từ 0 trở lên.';
  else if (Number(price.toFixed(digits)) !== price)
    issues.price = digits ? 'Giá vé có tối đa hai chữ số thập phân.' : 'Giá vé phải là số nguyên.';
  if (!Number.isSafeInteger(capacity) || capacity < 1)
    issues.capacity = 'Cần ít nhất 1 vé hoặc 1 ghế được chọn.';
  if (!Number.isSafeInteger(minPerOrder) || minPerOrder < 1)
    issues.minPerOrder = 'Nhập số nguyên từ 1 trở lên.';
  else if (minPerOrder > maxPerOrder && maxPerOrder > 0)
    issues.minPerOrder = 'Số vé tối thiểu không được vượt quá ' + maxPerOrder + ' vé mỗi đơn.';
  if (!Number.isSafeInteger(maxPerOrder) || maxPerOrder < 1)
    issues.maxPerOrder = 'Nhập số nguyên từ 1 trở lên.';
  else if (maxPerOrder > capacity && capacity > 0)
    issues.maxPerOrder = 'Tối đa ' + capacity + ' vé theo số lượng dự kiến.';
  if (!Number.isFinite(Date.parse(saleStartAt))) issues.saleStartAt = 'Chọn giờ mở bán.';
  if (!Number.isFinite(Date.parse(saleEndAt))) issues.saleEndAt = 'Chọn giờ đóng bán.';
  else if (Date.parse(saleEndAt) <= Date.parse(saleStartAt))
    issues.saleEndAt = 'Giờ đóng bán phải sau giờ mở bán.';
  return issues;
}

function newTicket(show: ShowData, offline: boolean): TicketTypeData {
  const now = Date.now();
  return {
    id: crypto.randomUUID(),
    name: '',
    price: 0,
    capacity: 10,
    minPerOrder: 1,
    maxPerOrder: 10,
    saleStartAt: localTime(new Date(now)),
    saleEndAt: Date.parse(show.startAt) > now ? show.startAt : localTime(new Date(now + 3600_000)),
    salesMode: offline ? TicketSalesMode.Unconfigured : TicketSalesMode.GeneralAdmission,
  };
}

function activeSeats(section: MapSectionDto) {
  return section.rows.flatMap((r) => r.seats?.filter((s) => s.isActive).map((s) => s.id) ?? []);
}

function takenSeats(show: ShowData, ticket: TicketTypeData, section: MapSectionDto) {
  return new Set(
    show.ticketTypes
      .filter((t) => t.id !== ticket.id && t.status !== 3 && t.seatMapSectionId === section.id)
      .flatMap((t) => (t.seatDefinitionIds?.length ? t.seatDefinitionIds : activeSeats(section)))
  );
}

type TicketProps = Pick<
  StepScheduleProps,
  'canEditEvent' | 'canEditTicketLinks' | 'onUploadTicketImage' | 'uploadingTicket' | 'currency'
> & {
  show: ShowData;
  ticket?: TicketTypeData;
  sections: MapSectionDto[];
  offline: boolean;
  onCancel: () => void;
  onSave: (ticket: TicketTypeData) => void;
};

export function TicketDialog({
  show,
  ticket,
  sections,
  offline,
  onCancel,
  onSave,
  canEditEvent = true,
  canEditTicketLinks = true,
  onUploadTicketImage,
  uploadingTicket,
  currency = DEFAULT_CURRENCY,
}: TicketProps) {
  const [form, setForm] = useState(() => ticket ?? newTicket(show, offline));
  const [free, setFree] = useState(ticket?.price === 0);
  const [submitted, setSubmitted] = useState(false);
  const [uploadError, setUploadError] = useState('');
  const [busy, setBusy] = useState(false);
  const id = useId();
  const digits = minorUnitDigits(currency);
  const issues = submitted ? validate(form, digits) : {};
  const locked = ticket?.backendId ? !canEditTicketLinks : !canEditEvent;
  const section = sections.find((s) => s.id === form.seatMapSectionId);
  const seated = section?.type === 1;
  const taken = seated ? takenSeats(show, form, section) : new Set<string>();
  const available = seated ? activeSeats(section).filter((s) => !taken.has(s)) : [];
  const selected = new Set(form.seatDefinitionIds);
  const kind = ticketKind(form, sections);
  const patch = (data: Partial<TicketTypeData>) => setForm((f) => ({ ...f, ...data }));
  const save = () => {
    const invalid = Object.keys(validate(form, digits));
    if (invalid.length) {
      setSubmitted(true);
      requestAnimationFrame(() => {
        const el = document.getElementById(id + invalid[0]) as HTMLInputElement | null;
        if (el?.disabled) document.getElementById('ticket-map-section')?.focus();
        else el?.focus();
      });
      return;
    }
    const saved = { ...form, name: form.name.trim(), plannedCapacity: form.capacity };
    onSave(
      offline
        ? saved
        : {
            ...saved,
            salesMode: TicketSalesMode.GeneralAdmission,
            seatMapSectionId: undefined,
            seatDefinitionIds: undefined,
            plannedSeatType: undefined,
          }
    );
  };
  function withCapacity(capacity: number) {
    if (!capacity) return { capacity };
    return {
      capacity,
      maxPerOrder: Math.min(form.maxPerOrder, capacity),
      minPerOrder: Math.min(form.minPerOrder, capacity),
    };
  }
  const selectKind = (next: keyof typeof kindLabels | undefined) => {
    patch({
      seatMapSectionId: undefined,
      seatDefinitionIds: undefined,
      plannedSeatType: next === 'free-standing' ? undefined : next,
      salesMode:
        next === 'free-standing' ? TicketSalesMode.GeneralAdmission : TicketSalesMode.Unconfigured,
    });
  };
  const selectSection = (value: string) => {
    const next = sections.find((s) => s.id === value);
    if (!next) {
      selectKind(kind === 'free-standing' ? undefined : kind);
      return;
    }
    const seats = next.type === 1 ? activeSeats(next) : [];
    const assigned = next.type === 1 ? takenSeats(show, form, next) : new Set<string>();
    const chosen = seats.filter((seat) => !assigned.has(seat));
    const capacity =
      next.type === 1
        ? seats.length
          ? chosen.length
          : next.seatCount
        : (next.gaCapacity ?? form.capacity);
    patch({
      ...withCapacity(capacity),
      seatMapSectionId: next.id,
      seatDefinitionIds: seats.length ? chosen : undefined,
      plannedSeatType: next.type === 1 ? 'seat' : 'ga',
      salesMode: TicketSalesMode.Mapped,
    });
  };
  const chooseSeats = (ids: string[]) =>
    patch({ ...withCapacity(ids.length), seatDefinitionIds: ids });
  const pickImage = async (file?: File) => {
    if (!file || !onUploadTicketImage) return;
    setUploadError('');
    if (file.size > 10 * 1024 * 1024) {
      setUploadError('Ảnh vé tối đa 10 MB.');
      return;
    }
    setBusy(true);
    try {
      patch({ image: await onUploadTicketImage(file) });
    } catch {
      setUploadError('Không tải được ảnh vé. Hãy thử lại.');
    } finally {
      setBusy(false);
    }
  };
  const field = (key: Field, label: string, type: string, disabled = !canEditEvent) => {
    const value = form[key];
    const error = issues[key];
    return (
      <div className="sch-field">
        <label htmlFor={id + key}>{label}</label>
        {key === 'name' && <Ticket />}
        <input
          id={id + key}
          name={key}
          type={type}
          required
          disabled={disabled}
          aria-invalid={!!error}
          aria-describedby={error ? id + key + 'error' : undefined}
          value={Number.isNaN(value) ? '' : value}
          min={type === 'number' ? (key === 'price' ? 0 : 1) : undefined}
          step={type === 'number' ? (key === 'price' && digits ? 0.01 : 1) : undefined}
          maxLength={key === 'name' ? 50 : undefined}
          placeholder={key === 'name' ? 'Nhập tên loại vé' : key === 'price' ? '0' : undefined}
          onChange={(e) =>
            patch({ [key]: type === 'number' ? e.target.valueAsNumber : e.target.value })
          }
        />
        {error && (
          <p id={id + key + 'error'} className="sch-error">
            <CircleAlert />
            {error}
          </p>
        )}
      </div>
    );
  };
  return (
    <ScheduleDialog
      title={ticket ? 'Chỉnh sửa hạng vé' : 'Thêm hạng vé'}
      onCancel={onCancel}
      onSubmit={save}
      busy={busy || uploadingTicket || locked}
      submitLabel={
        <>
          <Check />
          Lưu hạng vé
        </>
      }
    >
      <p>
        Suất {dateText(show.startAt)} · {showTime(show)} · {timeZoneLabel}
      </p>
      {!offline && !isGaMode(form.salesMode) && (
        <p className="sch-hint">
          <Info />
          Khi lưu, vé trực tuyến sẽ chuyển sang bán tự do, không gắn khu.
        </p>
      )}
      {ticket?.backendId && (
        <p className="sch-hint">
          <Info />
          Tên, giá và lịch bán chỉ được chỉnh sửa khi sự kiện còn nháp.
        </p>
      )}
      <div className="sch-price">
        {field('name', 'Tên hạng vé', 'text')}
        <div>
          {field('price', 'Giá vé (' + currency + ')', 'number', !canEditEvent || free)}
          <label className="sch-choice sch-free" htmlFor={id + 'free'}>
            <input
              type="checkbox"
              name="free"
              id={id + 'free'}
              checked={free}
              disabled={!canEditEvent}
              onChange={(e) => {
                setFree(e.target.checked);
                if (e.target.checked) patch({ price: 0 });
              }}
            />
            Miễn phí
          </label>
        </div>
      </div>
      {offline && (
        <>
          <fieldset disabled={locked}>
            <legend>Loại chỗ</legend>
            <div className="sch-kinds">
              {(Object.keys(kindLabels) as (keyof typeof kindLabels)[]).map((key) => (
                <label className="sch-choice" key={key} htmlFor={id + key}>
                  <input
                    type="radio"
                    id={id + key}
                    name="kind"
                    value={key}
                    checked={kind === key}
                    onChange={() => selectKind(key)}
                  />
                  {kindLabels[key]}
                </label>
              ))}
            </div>
            {kind !== 'free-standing' && (
              <p className="sch-hint">
                <Info />
                {kind === 'seat'
                  ? 'Gắn từng ghế sau khi lưu nháp. Số ghế được chọn phải khớp số vé.'
                  : kind === 'ga'
                    ? 'Gắn hạng vé với khu đứng trên sơ đồ.'
                    : 'Bạn có thể chọn khu và ghế sau khi lưu nháp.'}
              </p>
            )}
          </fieldset>
          {(sections.length > 0 || form.seatMapSectionId) && kind !== 'free-standing' && (
            <div>
              <label htmlFor="ticket-map-section">Khu vực sơ đồ ghế</label>
              <select
                name="section"
                id="ticket-map-section"
                disabled={locked}
                value={form.seatMapSectionId ?? ''}
                onChange={(e) => selectSection(e.target.value)}
              >
                <option value="">Gắn khu sau</option>
                {!section && form.seatMapSectionId && (
                  <option value={form.seatMapSectionId}>Khu đã gắn chưa tải được</option>
                )}
                {sections
                  .filter((s) => !kind || kind === (s.type === 1 ? 'seat' : 'ga'))
                  .map((s) => (
                    <option key={s.id} value={s.id}>
                      {s.name} · {s.type === 1 ? 'Ghế đánh số' : 'Tự do'} ·{' '}
                      {s.type === 1 ? s.seatCount : (s.gaCapacity ?? 0)} chỗ
                    </option>
                  ))}
              </select>
            </div>
          )}
          {seated && activeSeats(section).length > 0 && (
            <fieldset disabled={locked} className="sch-seats">
              <legend>
                Ghế được mở bán ({selected.size}/{available.length} ghế khả dụng)
              </legend>
              <div className="sch-actions">
                <button type="button" onClick={() => chooseSeats(available)}>
                  Chọn tất cả ghế trống
                </button>
                <button type="button" onClick={() => chooseSeats([])}>
                  Bỏ chọn
                </button>
              </div>
              <div>
                {section.rows.map((row) => (
                  <div className="sch-actions" key={row.id ?? row.rowLabel}>
                    {row.seats
                      ?.filter((s) => s.isActive)
                      .map((s) => (
                        <label key={s.id} className="sch-choice" htmlFor={id + s.id}>
                          <input
                            type="checkbox"
                            id={id + s.id}
                            name="seats"
                            value={s.id}
                            checked={selected.has(s.id)}
                            disabled={taken.has(s.id)}
                            onChange={(e) => {
                              if (e.target.checked) selected.add(s.id);
                              else selected.delete(s.id);
                              chooseSeats(available.filter((seat) => selected.has(seat)));
                            }}
                          />
                          <span>
                            {row.rowLabel}-{s.seatNumber}
                          </span>
                        </label>
                      ))}
                  </div>
                ))}
              </div>
            </fieldset>
          )}
        </>
      )}
      <div className="sch-quantity">
        {field(
          'capacity',
          'Số vé dự kiến',
          'number',
          locked || seated || (!!form.seatMapSectionId && !section)
        )}
        {field('minPerOrder', 'Tối thiểu mỗi đơn', 'number')}
        {field('maxPerOrder', 'Tối đa mỗi đơn', 'number')}
      </div>
      <div className="sch-dates sch-rule">
        {field('saleStartAt', 'Mở bán', 'datetime-local')}
        {field('saleEndAt', 'Đóng bán', 'datetime-local')}
      </div>
      <details className="sch-extra">
        <summary>
          <ChevronDown /> Mô tả quyền lợi và thông tin bổ sung
        </summary>
        <label htmlFor={id + 'description'}>Thông tin vé</label>
        <textarea
          id={id + 'description'}
          name="description"
          disabled={!canEditEvent}
          rows={3}
          maxLength={1000}
          value={form.description ?? ''}
          onChange={(e) => patch({ description: e.target.value })}
        />
        {form.image ? (
          <div className="sch-actions">
            <ScopedMediaImage mediaId={form.image} alt="Ảnh vé" />
            <button type="button" disabled={!canEditEvent} onClick={() => patch({ image: '' })}>
              <X />
              Xóa ảnh vé
            </button>
          </div>
        ) : (
          onUploadTicketImage && (
            <>
              <label htmlFor={id + 'image'}>Ảnh vé · tối đa 10 MB</label>
              <input
                type="file"
                id={id + 'image'}
                name="image"
                disabled={!canEditEvent || uploadingTicket || busy}
                accept="image/jpeg,image/png,image/webp"
                onChange={(e) => {
                  void pickImage(e.target.files?.[0]);
                  e.target.value = '';
                }}
              />
            </>
          )
        )}
        {uploadError && (
          <p role="alert" className="sch-error">
            <CircleAlert />
            {uploadError}
          </p>
        )}
      </details>
    </ScheduleDialog>
  );
}
