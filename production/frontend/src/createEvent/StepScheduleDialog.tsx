import { useLayoutEffect, useId, useRef, useState, type ReactNode } from 'react';
import { CircleAlert, Info, Plus, X } from 'lucide-react';
import type { MapSectionDto } from '../shared/mapApi';
import {
  copyError,
  copyTimes,
  dateText,
  duplicateShow,
  saleClosing,
  slotFor,
  ticketCount,
  timeText,
  timeZoneLabel,
  type CopySlot,
  type ShowData,
} from './schedule';

export function ScheduleDialog({
  title,
  onCancel,
  onSubmit,
  children,
  submitLabel,
  busy,
}: {
  title: string;
  onCancel: () => void;
  onSubmit: () => void;
  children: ReactNode;
  submitLabel: ReactNode;
  busy?: boolean;
}) {
  const ref = useRef<HTMLDialogElement>(null);
  const id = useId();
  useLayoutEffect(() => {
    const el = ref.current!;
    el.showModal();
    el.querySelector<HTMLInputElement>('input:not(:disabled)')?.focus();
    return () => el.close();
  }, []);
  return (
    <dialog
      ref={ref}
      className="ew-schedule-dialog"
      aria-labelledby={id}
      onCancel={(event) => {
        event.preventDefault();
        onCancel();
      }}
    >
      <form
        noValidate
        method="dialog"
        onSubmit={(event) => {
          event.preventDefault();
          if (!busy) onSubmit();
        }}
      >
        <div className="sch-row">
          <h1 id={id}>{title}</h1>
          <button className="sch-icon" type="button" aria-label="Đóng" onClick={onCancel}>
            <X />
          </button>
        </div>
        {children}
        <div className="sch-row sch-footer">
          <button type="button" onClick={onCancel}>
            Hủy
          </button>
          <button type="submit" className="sch-primary" disabled={busy}>
            {submitLabel}
          </button>
        </div>
      </form>
    </dialog>
  );
}

export function DuplicateDialog({
  source,
  shows,
  sections,
  onCancel,
  onCreate,
}: {
  source: ShowData;
  shows: ShowData[];
  sections: MapSectionDto[];
  onCancel: () => void;
  onCreate: (copies: ShowData[]) => void;
}) {
  const [slots, setSlots] = useState(() => [slotFor(source, source.startAt.slice(0, 10))]);
  const [closeEarly, setCloseEarly] = useState(true);
  const [submitted, setSubmitted] = useState(false);
  const id = useId();
  const issues = slots.map((_, i) => copyError(source, shows, slots, closeEarly, i));
  const count = ticketCount(source);
  const tickets = source.ticketTypes;
  const first = tickets[0];
  const allOpen = tickets.every((t) => t.saleStartAt === first.saleStartAt);
  const allEnd = tickets.every((t) => t.saleEndAt === first.saleEndAt);
  const allMax = tickets.every((t) => t.maxPerOrder === first.maxPerOrder);
  const update = (slot: CopySlot, change: Partial<CopySlot>) =>
    setSlots(slots.map((s) => (s === slot ? { ...s, ...change } : s)));
  const submit = () => {
    setSubmitted(true);
    const index = issues.findIndex(Boolean);
    if (index !== -1) {
      const slot = slots[index];
      requestAnimationFrame(() => document.getElementById(slot.id + issues[index]?.field)?.focus());
      return;
    }
    onCreate(slots.map((s) => duplicateShow(source, s, closeEarly, sections)));
  };
  return (
    <ScheduleDialog
      title="Nhân bản suất diễn"
      onCancel={onCancel}
      onSubmit={submit}
      submitLabel={
        <>
          <Plus /> Tạo {slots.length} suất diễn
        </>
      }
    >
      <p>
        Tạo các suất mới từ suất {dateText(source.startAt)}, giữ nguyên {tickets.length} hạng vé
        {first && allMax ? ' và giới hạn ' + first.maxPerOrder + ' vé mỗi đơn' : ''}.{' '}
        {tickets.some((t) => t.seatMapSectionId) && 'Gắn lại khu vực và ghế trên sơ đồ từng suất.'}
      </p>
      <div className="sch-row">
        <h2>Ngày diễn mới</h2>
        <button
          type="button"
          onClick={() => {
            const next = slotFor(
              source,
              slots[slots.length - 1].date || source.startAt.slice(0, 10)
            );
            setSlots([...slots, next]);
            requestAnimationFrame(() => document.getElementById(next.id + 'date')?.focus());
          }}
        >
          <Plus /> Thêm ngày
        </button>
      </div>
      {slots.map((slot, i) => {
        const error = submitted && issues[i];
        const end = copyTimes(source, slot).endAt;
        const anotherDay = end && end.slice(0, 10) !== slot.date;
        return (
          <fieldset className="sch-copy-slot" key={slot.id}>
            <legend className="sr-only">Suất mới {i + 1}</legend>
            {(['date', 'start', 'end'] as const).map((key, j) => (
              <div key={key}>
                <label htmlFor={slot.id + key}>
                  {['Ngày diễn', 'Bắt đầu', 'Kết thúc'][j]}
                  {key === 'end' && anotherDay ? ' ' + dateText(end, true) : ''}
                </label>
                <input
                  type={key === 'date' ? 'date' : 'time'}
                  name={slot.id + key}
                  id={slot.id + key}
                  required
                  value={slot[key]}
                  aria-invalid={!!error && error.field === key}
                  aria-describedby={error && error.field === key ? slot.id + 'error' : undefined}
                  onChange={(e) => update(slot, { [key]: e.target.value })}
                />
              </div>
            ))}
            <button
              type="button"
              aria-label={'Xóa ngày diễn ' + (i + 1)}
              className="sch-icon"
              disabled={slots.length === 1}
              onClick={() => setSlots(slots.filter((s) => s !== slot))}
            >
              <X />
            </button>
            {error && (
              <p id={slot.id + 'error'} className="sch-error">
                <CircleAlert />
                {error.message}
              </p>
            )}
          </fieldset>
        );
      })}
      {first && (
        <>
          <label className="sch-choice sch-rule" htmlFor={id}>
            <input
              type="checkbox"
              name="closeEarly"
              id={id}
              checked={closeEarly}
              onChange={(e) => setCloseEarly(e.target.checked)}
            />
            Đóng bán trước giờ diễn 30 phút
          </label>
          <dl className="sch-copy-summary">
            <div>
              <dt>{allOpen ? 'Cùng mở bán' : 'Mở bán'}</dt>
              <dd>{allOpen ? timeText(first.saleStartAt) : 'Theo từng hạng vé gốc'}</dd>
            </div>
            {closeEarly ? (
              slots.map((slot) => (
                <div key={slot.id}>
                  <dt>Đóng bán suất {dateText(slot.date, true)}</dt>
                  <dd>{timeText(saleClosing(copyTimes(source, slot).startAt))}</dd>
                </div>
              ))
            ) : (
              <div>
                <dt>Giữ nguyên lịch đóng bán</dt>
                <dd>{allEnd ? timeText(first.saleEndAt) : 'Theo từng hạng vé gốc'}</dd>
              </div>
            )}
          </dl>
        </>
      )}
      <div className="sch-row sch-rule sch-copy-total" role="status">
        Thêm {slots.length} suất × {count} vé <strong>+{slots.length * count} vé</strong>
      </div>
      <p className="sch-warning sch-rule">
        <Info />
        Kiểm tra {timeZoneLabel} trước khi lưu. Giờ diễn sẽ bị khóa trong bản nháp.
      </p>
    </ScheduleDialog>
  );
}
