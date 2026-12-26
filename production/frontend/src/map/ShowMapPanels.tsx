import { useEffect, useId, useRef, useState, type CSSProperties, type ReactNode } from 'react';
import {
  Check,
  ChevronDown,
  ChevronRight,
  CircleCheck,
  Keyboard,
  Pencil,
  Plus,
  Trash2,
  Armchair,
  CircleAlert,
} from 'lucide-react';
import type { TicketTypeDto, ShowEditorDto, ShowPreviewDto } from '../shared/catalogApi';
import {
  defaultRowLabel,
  displaySeatRows,
  zoneSeatCapacity,
  type EditorSeat,
  type EditorZone,
} from './mapModel';
import { formatCurrency } from './MapEditorUnifiedComponents';
import { MAP_LIMITS } from './mapValidation';
import {
  ticketForZone,
  ticketCount,
  ticketMapped,
  zoneCaption,
  zoneColors,
  showDate,
  showTime,
  type ShowMapSummary,
} from './showMapLayout';

export function ZoneList({
  zones,
  tickets,
  selected,
  onSelect,
  onDraw,
}: {
  zones: EditorZone[];
  tickets?: TicketTypeDto[];
  selected: EditorZone | null;
  onSelect: (zone: EditorZone) => void;
  onDraw?: () => void;
}) {
  return (
    <>
      <div className="sm-row">
        <h2>{zones.length} khu vực</h2>
        {onDraw && (
          <button className="sm-btn" type="button" onClick={onDraw}>
            <Plus /> Thêm khu
          </button>
        )}
      </div>
      <ul className="sm-zones">
        {zones.map((z) => (
          <li key={z.clientId}>
            <button
              type="button"
              aria-label={(onDraw ? 'Thu nhỏ về khu vực ' : 'Chỉnh khu vực ') + z.name}
              className="sm-zone"
              aria-pressed={onDraw ? selected === z : undefined}
              style={{ '--zone': z.color } as CSSProperties}
              onClick={() => onSelect(z)}
            >
              <i className="sm-dot" />
              <strong>{z.name}</strong>
              <span>
                {!tickets && z.type === 0 && !z.gaCapacity
                  ? 'Đứng tự do (GA)'
                  : zoneCaption(z, tickets && ticketForZone(z, tickets))}
              </span>
              {selected === z ? <ChevronDown /> : <ChevronRight />}
            </button>
          </li>
        ))}
      </ul>
      {!onDraw && zones.length > 0 && <p>Chọn khu vực để quay lại chỉnh bố cục.</p>}
      {onDraw && !selected && zones.length > 0 && (
        <p>
          Chọn một khu vực trên canvas hoặc bấm <kbd>D</kbd> để vẽ khu vực mới.
        </p>
      )}
      {onDraw && zones.length === 0 && (
        <p>
          Chọn <strong>Vẽ khu</strong> rồi đánh dấu ít nhất ba góc trên sơ đồ. Bạn có thể tạo khu
          đứng tự do hoặc thêm hàng ghế đánh số.
        </p>
      )}
    </>
  );
}

function RowSize({
  label,
  value,
  onSave,
  max,
  disabled,
}: {
  label: string;
  value: number;
  onSave: (next: number) => void;
  max: number;
  disabled: boolean;
}) {
  const [draft, setDraft] = useState<string | null>(null);
  return (
    <label>
      {label}
      <input
        type="number"
        min={1}
        max={max}
        disabled={disabled}
        value={draft ?? (value || '')}
        placeholder="Khác nhau"
        onChange={(e) => setDraft(e.target.value)}
        onBlur={(e) => {
          // Resizing on each digit would discard existing rows while typing e.g. 12 → 13.
          const next = e.currentTarget.valueAsNumber;
          setDraft(null);
          if (Number.isInteger(next) && next > 0 && next <= max && next !== value) onSave(next);
        }}
        onKeyDown={(e) => {
          if (e.key !== 'Enter') return;
          e.preventDefault();
          e.stopPropagation();
          e.currentTarget.blur();
        }}
      />
    </label>
  );
}

function seatsByX(seats?: EditorSeat[]) {
  // Never drop or renumber a partially positioned row using placeholder coordinates.
  if (
    !seats ||
    seats.length < 2 ||
    seats.some(
      (seat) => seat.positioned === false || !Number.isFinite(seat.x) || !Number.isFinite(seat.y)
    )
  )
    return null;
  const sorted = [...seats].sort((a, b) => a.x - b.x);
  return sorted[0].x === sorted[sorted.length - 1].x ? null : sorted;
}

function seatOrder(zone: EditorZone) {
  // The API may return seats in number order, independent of their positions on the map.
  for (const row of zone.rows) {
    if (!row.seats) {
      if (zone.points.length >= 6 && row.seatCount > 1) return 'normal';
      continue;
    }
    const seats = seatsByX(row.seats);
    if (seats) return Number(seats[0].n) > Number(seats[seats.length - 1].n) ? 'reverse' : 'normal';
  }
  return null;
}

export function ZoneSetup({
  zone,
  patch,
  onDelete,
  drawing,
  template = false,
  onFinish,
  children,
  exactSeatMode,
  setExactSeatMode,
  ticket,
}: {
  zone: EditorZone;
  patch: (patch: Partial<EditorZone>) => void;
  onDelete: () => void;
  drawing: boolean;
  template?: boolean;
  onFinish?: () => void;
  children?: ReactNode;
  exactSeatMode: boolean;
  setExactSeatMode: (next: boolean) => void;
  ticket?: TicketTypeDto;
}) {
  const nameRef = useRef<HTMLInputElement>(null);
  const orderHintId = useId();
  const order = !drawing && zone.type === 1 ? seatOrder(zone) : null;
  const rows = zone.rows;
  const uniform = rows.every((row) => row.seatCount === rows[0]?.seatCount);
  const manual = rows.some((row) => row.seats != null);
  const first = rows[0]?.label ?? 'A';
  const rowOptions = Array.from({ length: MAP_LIMITS.rowsPerSection }, (_, i) =>
    defaultRowLabel(i)
  );
  const changeType = (type: 0 | 1) => {
    if (type === zone.type) return;
    setExactSeatMode(false);
    patch(
      type === 0
        ? { type, rows: [] }
        : { type, rows: [{ label: 'A', seatCount: 10 }], gaCapacity: 0 }
    );
  };
  return (
    <section className="sm-setup">
      <div className="sm-row">
        <h2>
          {drawing ? (
            'Khu vực mới'
          ) : (
            <label htmlFor="zone-name" title="Đổi tên khu vực">
              <span className="sr-only">Thuộc tính khu vực</span>
              <input
                ref={nameRef}
                id="zone-name"
                aria-label="Tên khu vực"
                value={zone.name}
                onChange={(e) => patch({ name: e.target.value })}
              />
            </label>
          )}
        </h2>
        {!drawing && (
          <button
            type="button"
            className="sm-link"
            onClick={() => {
              nameRef.current?.focus();
              nameRef.current?.select();
            }}
          >
            <Pencil />
            Đổi tên
          </button>
        )}
      </div>
      {drawing && (
        <label>
          Tên khu vực
          <input value={zone.name} onChange={(e) => patch({ name: e.target.value })} />
        </label>
      )}
      <div className="sm-kind" role="group" aria-label="Loại khu vực">
        <button
          type="button"
          aria-label="Ghế cố định"
          aria-pressed={zone.type === 1}
          onClick={() => changeType(1)}
        >
          {zone.type === 1 && <Check />} Ghế đánh số
        </button>
        <button
          type="button"
          aria-label="Tự do (GA)"
          aria-pressed={zone.type === 0}
          onClick={() => changeType(0)}
        >
          {zone.type === 0 && <Check />} Đứng tự do (GA)
        </button>
      </div>
      {zone.type === 0 ? (
        <>
          <label>
            Sức chứa (vé)
            <input
              type="number"
              min={0}
              max={MAP_LIMITS.gaCapacity}
              value={zone.gaCapacity || ''}
              placeholder={
                template
                  ? 'Chưa đặt sức chứa'
                  : ticket
                    ? ticket.capacity.toLocaleString('vi-VN') + ' vé theo hạng vé'
                    : 'Theo hạng vé khi gắn'
              }
              onChange={(e) =>
                patch({
                  gaCapacity: Math.min(
                    MAP_LIMITS.gaCapacity,
                    Math.max(0, Math.trunc(Number(e.target.value)))
                  ),
                })
              }
            />
          </label>
          <p>
            {template
              ? 'Nhập sức chứa tối đa của khu đứng hoặc để trống để đặt sau.'
              : 'Vé GA cho phép đứng ở bất kỳ vị trí nào trong khu đã chọn. Để trống nếu chỉ dùng số vé của hạng vé.'}
          </p>
          {ticket && (
            <p>
              Đã gắn {ticket.capacity.toLocaleString('vi-VN')} vé · {ticket.name}
            </p>
          )}
        </>
      ) : (
        <>
          <div className="sm-grid">
            <label>
              Hàng đầu
              <select
                aria-label="Hàng đầu"
                value={first}
                onChange={(e) => {
                  const start = rowOptions.indexOf(e.target.value);
                  patch({
                    rows: rows.map((row, i) => ({ ...row, label: defaultRowLabel(start + i) })),
                  });
                }}
              >
                {!rowOptions.includes(first) && <option>{first}</option>}
                {rowOptions.map((label) => (
                  <option key={label}>{label}</option>
                ))}
              </select>
            </label>
            <RowSize
              label="Số hàng"
              disabled={manual}
              max={MAP_LIMITS.rowsPerSection}
              value={rows.length}
              onSave={(n) =>
                patch({
                  rows: Array.from(
                    { length: n },
                    (_, i) =>
                      rows[i] ?? {
                        label: defaultRowLabel(Math.max(0, rowOptions.indexOf(first)) + i),
                        seatCount: rows[0]?.seatCount ?? 10,
                      }
                  ),
                })
              }
            />
            <RowSize
              label="Ghế mỗi hàng"
              disabled={manual}
              max={MAP_LIMITS.seatsPerRow}
              value={uniform ? (rows[0]?.seatCount ?? 0) : 0}
              onSave={(n) => patch({ rows: rows.map((row) => ({ ...row, seatCount: n })) })}
            />
          </div>
          {manual && !drawing && zone.points.length >= 6 && (
            <p>
              Khu có bố cục ghế chi tiết.{' '}
              <button
                type="button"
                className="sm-link"
                onClick={() => {
                  if (
                    window.confirm(
                      'Tạo lại lưới sẽ thay vị trí, số ghế và cách đánh số tùy chỉnh. Tiếp tục?'
                    )
                  )
                    patch({
                      rows: rows.map(({ id, label, seatCount }) => ({ id, label, seatCount })),
                    });
                }}
              >
                Tạo lại toàn bộ lưới
              </button>
            </p>
          )}
          {!drawing && (
            <label className="sm-row">
              Đánh số ghế
              <select
                value={order ?? 'normal'}
                disabled={!order}
                aria-describedby={order ? undefined : orderHintId}
                onChange={(e) => {
                  if (!order) return;
                  const reverse = e.target.value === 'reverse';
                  const layout = displaySeatRows(zone);
                  patch({
                    rows: rows.map((row, i) => {
                      // Imported maps may have explicit seats but no polygon to generate a grid.
                      const seats = seatsByX(row.seats ?? layout[i]?.seats);
                      if (!seats) return row;
                      return {
                        ...row,
                        seats: seats.map((seat, j) => ({
                          ...seat,
                          n: String(reverse ? seats.length - j : j + 1),
                        })),
                      };
                    }),
                  });
                }}
              >
                <option value="normal">Từ trái sang phải</option>
                <option value="reverse">Từ phải sang trái</option>
              </select>
            </label>
          )}
          {!drawing && !order && (
            <p id={orderHintId}>
              Để đổi chiều đánh số, hãy vẽ khu vực hoặc đặt vị trí cho ít nhất hai ghế cạnh nhau
              trong cùng một hàng.
            </p>
          )}
          <div className="sm-row sm-total">
            <span>
              {rows.length} hàng{' '}
              {uniform && rows.length > 0 ? '× ' + rows[0].seatCount + ' ghế' : ''}
            </span>
            <strong>{zoneSeatCapacity(zone)} ghế</strong>
          </div>
          {!drawing && (
            <details
              className="sm-advanced"
              open={exactSeatMode}
              onToggle={(e) => setExactSeatMode(e.currentTarget.open)}
            >
              <summary className="sm-btn">
                <Armchair /> Chỉnh từng ghế
              </summary>
              {children}
            </details>
          )}
        </>
      )}
      <details className="sm-colors" open={drawing}>
        <summary>Màu khu vực</summary>
        <div>
          {zoneColors.map((color, i) => (
            <button
              key={color}
              style={{ backgroundColor: color }}
              type="button"
              aria-label={'Màu ' + ['xanh ngọc', 'vàng', 'xanh dương', 'tím', 'đỏ', 'xanh nhạt'][i]}
              aria-pressed={zone.color === color}
              onClick={() => patch({ color })}
            >
              {zone.color === color && <Check />}
            </button>
          ))}
          <input
            type="color"
            aria-label="Màu tùy chỉnh"
            value={zone.color}
            onChange={(e) => patch({ color: e.target.value })}
          />
        </div>
      </details>
      {drawing && (
        <>
          <button
            className="sm-btn sm-primary sm-edit"
            type="button"
            disabled={!onFinish}
            onClick={onFinish}
          >
            <Check /> Hoàn tất khu vực
          </button>
          <p>
            Chạm ít nhất ba điểm để vẽ. Chạm lại điểm đầu hoặc chọn Hoàn tất để khép kín khu vực.
          </p>
        </>
      )}
      <p className="sm-footnote">
        <Keyboard />
        Nhấn Enter để hoàn tất khi vẽ khu. Nhấn Esc để hủy.
      </p>
      {!drawing && (
        <button
          type="button"
          className="sm-link sm-danger"
          onClick={onDelete}
          aria-label="Xóa khu vực"
        >
          <Trash2 /> Xóa khu vực
        </button>
      )}
    </section>
  );
}

export function TicketAssignments({
  summary,
  zones,
  onAssign,
  onUnassign,
  onSelect,
}: {
  summary: ShowMapSummary;
  zones: EditorZone[];
  onAssign: (ticketId: string, zoneKey: string) => void;
  onUnassign: (ticketId: string) => void;
  onSelect: (clientId: string) => void;
}) {
  const { items, active, assigned, ga, seats, count, issues, mismatches, free } = summary;
  return (
    <>
      <div className="sm-row">
        <h2>Gắn hạng vé</h2>
        <span className={issues.length ? 'sm-warn' : 'sm-success'}>
          {assigned.length}/{active.length - free.length} đã gắn
        </span>
      </div>
      <p>Chọn hạng vé tương ứng với từng khu vực.</p>
      {items.map(({ zone, ticket }) => (
        <label
          className="sm-assignment"
          key={zone.clientId}
          style={{ '--zone': zone.color } as CSSProperties}
        >
          <span className="sm-row">
            <strong>
              <i className="sm-dot" />
              {zone.name}
            </strong>
            <span>{zoneCaption(zone, ticket)}</span>
          </span>
          <select
            aria-label={'Hạng vé khu ' + zone.name}
            value={ticket?.id ?? ''}
            onFocus={() => onSelect(zone.clientId)}
            onChange={(e) =>
              e.target.value
                ? onAssign(e.target.value, zone.id || zone.clientId)
                : ticket && onUnassign(ticket.id)
            }
          >
            <option value="">{ticket ? 'Bỏ gắn vé' : 'Chọn hạng vé'}</option>
            {active.map((t) => (
              <option key={t.id} value={t.id} disabled={t !== ticket && ticketMapped(t, zones)}>
                {t.name} · {formatCurrency(t.price, t.currency)}
                {t !== ticket && ticketMapped(t, zones) ? ' (đã gắn)' : ''}
              </option>
            ))}
          </select>
          {ticket &&
            zone.type === 1 &&
            (ticket.seatDefinitionIds?.length &&
            ticket.seatDefinitionIds.length < zoneSeatCapacity(zone) ? (
              <span className="sm-warn">
                Đang gắn {ticket.seatDefinitionIds.length}/{zoneSeatCapacity(zone)} ghế. Lưu cấu
                hình sẽ gắn toàn bộ ghế đang hoạt động.
              </span>
            ) : (
              (ticket.plannedCapacity ?? ticket.capacity) !== zoneSeatCapacity(zone) && (
                <span className="sm-warn">
                  Khi lưu, {zoneSeatCapacity(zone)} ghế hoạt động sẽ thay cho{' '}
                  {ticket.plannedCapacity ?? ticket.capacity} vé dự kiến.
                </span>
              )
            ))}
        </label>
      ))}
      <div className="sm-summary" role="status">
        {issues.length ? (
          <>
            {issues.map((issue, i) => (
              <p key={i} className="sm-warn">
                <CircleAlert />
                {issue}
              </p>
            ))}
          </>
        ) : (
          <>
            <strong className={mismatches.length ? 'sm-warn' : 'sm-success'}>
              <CircleCheck />
              {mismatches.length
                ? 'Kiểm tra chênh lệch số ghế'
                : count.toLocaleString('vi-VN') + ' vé cho ' + assigned.length + ' khu vực'}
            </strong>
            <p>
              {ga} vé GA và {seats} ghế đánh số
              {free.length ? ' · ' + free.length + ' hạng bán tự do không dùng sơ đồ' : ''}.
            </p>
          </>
        )}
      </div>
    </>
  );
}

export function MapReview({
  show,
  summary,
  preview,
  pending,
  isDraft,
  saved,
  remaining,
  onEdit,
  onSelect,
}: {
  show: ShowEditorDto;
  summary: ShowMapSummary;
  preview: ShowPreviewDto | null;
  pending: boolean;
  isDraft: boolean;
  saved: boolean;
  remaining: number;
  onEdit: () => void;
  onSelect: (zone: EditorZone) => void;
}) {
  const { items, assigned, active, free } = summary;
  const count = saved ? ticketCount(active) : summary.count;
  const date = showDate(show.startAt);
  const issues = preview?.validationIssues ?? summary.issues;
  return (
    <>
      <div className="sm-row">
        <h2>
          <span className="sm-desktop">Vé suất {date}</span>
          <span className="sm-mobile">
            {active.length} hạng · {count} vé
          </span>
        </h2>
        <span className="sm-success">
          <CircleCheck />
          <span className="sm-desktop">
            {assigned.length}/{active.length - free.length} đã gắn
          </span>
          <span className="sm-mobile">{saved ? 'Đã lưu' : 'Bản nháp'}</span>
        </span>
      </div>
      <p className="sm-desktop">
        {showTime(show.startAt)} – {showTime(show.endAt)} ·{' '}
        {new Date(show.startAt).toLocaleDateString('vi-VN', {
          weekday: 'long',
          day: '2-digit',
          month: '2-digit',
          year: 'numeric',
        })}
      </p>
      {items.map(({ zone, ticket }) => (
        <button
          type="button"
          className="sm-preview-item"
          style={{ '--zone': zone.color } as CSSProperties}
          key={zone.clientId}
          onClick={() => onSelect(zone)}
        >
          <strong>
            <i className="sm-dot" />
            {zone.name}
          </strong>
          <span className="sm-desktop">{zoneCaption(zone, ticket)}</span>
          <span className="sm-mobile">
            {zone.type === 0
              ? (ticket?.capacity ?? zone.gaCapacity) + ' GA'
              : zoneSeatCapacity(zone) + ' ghế'}
          </span>
          <span className="sm-desktop">
            {ticket && ticket.name !== zone.name ? ticket.name + ' · ' : ''}
            {zone.type === 0
              ? 'Đứng tự do'
              : saved && ticket && ticket.capacity < zoneSeatCapacity(zone)
                ? `Đã gắn ${ticket.capacity}/${zoneSeatCapacity(zone)} ghế`
                : 'Ghế đánh số'}
          </span>
          <strong>{ticket ? formatCurrency(ticket.price, ticket.currency) : 'Chưa gắn vé'}</strong>
          <ChevronRight className="sm-mobile" />
        </button>
      ))}
      {free.map((ticket) => (
        <p key={ticket.id}>
          {ticket.name} · {ticket.capacity} vé tự do ·{' '}
          {formatCurrency(ticket.price, ticket.currency)}
        </p>
      ))}
      <div className="sm-row sm-total sm-desktop">
        <span>Tổng cộng</span>
        <strong>{count.toLocaleString('vi-VN')} vé</strong>
      </div>
      <div className={'sm-summary ' + (saved && !issues.length ? 'sm-desktop' : '')} role="status">
        {pending ? (
          <p>Đang kiểm tra sơ đồ…</p>
        ) : (
          <>
            <strong className={saved ? 'sm-success' : 'sm-warn'}>
              {saved && <CircleCheck />}
              {saved ? 'Đã lưu sơ đồ suất ' + date : 'Chưa lưu cấu hình suất ' + date}
            </strong>
            <p>
              {isDraft ? 'Sự kiện vẫn là bản nháp. ' : ''}
              {remaining
                ? 'Còn ' + remaining + ' suất chưa có sơ đồ.'
                : 'Tất cả các suất đã có sơ đồ.'}
            </p>
            {issues.map((issue) => (
              <p className="sm-warn" key={issue}>
                {issue}
              </p>
            ))}
            {!preview && saved && <p className="sm-warn">Chưa xác minh được điều kiện mở bán.</p>}
          </>
        )}
      </div>
      <button type="button" className="sm-btn sm-edit sm-desktop" onClick={onEdit}>
        <Pencil /> Sửa cách gắn vé
      </button>
    </>
  );
}

export function CanvasToolbar({ children }: { children: ReactNode }) {
  const ref = useRef<HTMLDivElement>(null);
  useEffect(() => {
    const bar = ref.current;
    if (!bar || 'focusGroup' in HTMLElement.prototype) return;
    const controls = Array.from(bar.querySelectorAll('button'));
    const setActive = (target: EventTarget | null) =>
      controls.forEach((b) => {
        b.tabIndex = b === target ? 0 : -1;
      });
    setActive(controls[0]);
    const onFocus = (e: FocusEvent) => setActive(e.target);
    const onKey = (e: KeyboardEvent) => {
      const i = controls.findIndex((b) => b === e.target);
      if (i < 0) return;
      const step = getComputedStyle(bar).direction === 'rtl' ? -1 : 1;
      const next = { ArrowLeft: i - step, ArrowRight: i + step, Home: 0, End: controls.length - 1 }[
        e.key
      ];
      if (next === undefined) return;
      e.preventDefault();
      controls[(next + controls.length) % controls.length].focus();
    };
    bar.addEventListener('focusin', onFocus);
    bar.addEventListener('keydown', onKey);
    return () => {
      bar.removeEventListener('focusin', onFocus);
      bar.removeEventListener('keydown', onKey);
    };
  }, []);
  return (
    <div
      ref={ref}
      role="toolbar"
      aria-label="Công cụ sơ đồ"
      {...{ focusgroup: 'toolbar wrap' }}
      className="sm-tools"
    >
      {children}
    </div>
  );
}
