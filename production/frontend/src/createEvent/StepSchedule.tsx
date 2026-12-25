import { useId, useState } from 'react';
import {
  ArrowUpRight,
  CalendarDays,
  CalendarRange,
  ChevronRight,
  Clock,
  Copy,
  Info,
  LockKeyhole,
  Map as MapIcon,
  Pencil,
  Plus,
  Trash2,
} from 'lucide-react';
import { useConfirm } from '../components/ui/ConfirmDialog';
import { isGaMode } from '../shared/catalogApi';
import { DEFAULT_CURRENCY, formatTicketPrice } from '../shared/money';
import { summarizeShow } from './review';
import {
  dateText,
  kindLabels,
  sectionsFor,
  showTime,
  ticketKind,
  timeText,
  timeZoneLabel,
  type ShowData,
  type StepScheduleProps,
  type TicketTypeData,
} from './schedule';
import { DuplicateDialog } from './StepScheduleDialog';
import { TicketDialog } from './StepScheduleTicket';
import './StepSchedule.css';

export { ticketDetailsSignature, type ShowData, type TicketTypeData } from './schedule';

function dayTitle(show: ShowData) {
  if (!show.startAt) return 'Suất diễn mới';
  const weekday = new Date(show.startAt).toLocaleDateString('vi-VN', { weekday: 'long' });
  return weekday[0].toUpperCase() + weekday.slice(1) + ', ' + dateText(show.startAt);
}

function monthTitle(show: ShowData) {
  return show.startAt
    ? 'Tháng ' + Number(show.startAt.slice(5, 7)) + '/' + show.startAt.slice(0, 4)
    : 'Chưa chọn ngày';
}

function showSummary(show: ShowData, props: StepScheduleProps) {
  const sections = sectionsFor(show, props);
  const row = summarizeShow(show, sections, props.offline ?? true);
  const missing = row.tickets.filter(
    (ticket) => !ticket.seatMapSectionId && !isGaMode(ticket.salesMode)
  );
  const ga = missing.filter((ticket) => ticketKind(ticket, sections) === 'ga').length;
  const seats = missing
    .filter((ticket) => ticketKind(ticket, sections) === 'seat')
    .reduce((n, t) => n + t.capacity, 0);
  const unresolved = missing.filter((ticket) => !ticketKind(ticket, sections)).length;
  const needs = [
    ga && ga + ' khu GA',
    seats && seats + ' ghế đánh số',
    unresolved && unresolved + ' hạng chưa chọn chỗ',
  ]
    .filter(Boolean)
    .join(' và ');
  const closed = show.status === 2 || show.status === 3;
  const remaining = row.tickets.length - row.configured;
  let summary = 'Chưa có sơ đồ';
  if (row.hasMap) summary = remaining ? 'Còn ' + remaining + ' hạng cần kiểm tra' : 'Đã có sơ đồ';
  if (show.hasMapDraft) summary = 'Còn bản nháp sơ đồ';
  if (!row.tickets.length) summary = 'Chưa có hạng vé';
  if (closed) summary = show.status === 2 ? 'Đã kết thúc' : 'Đã hủy';
  const hint = show.hasMapDraft
    ? 'Để giữ bản nháp sơ đồ, hãy thêm hoặc sửa vé trong mục “Quản lý hạng vé” trên sơ đồ.'
    : needs
      ? 'Cần gắn ' + needs + '.'
      : row.hasMap
        ? remaining
          ? 'Kiểm tra khu vực, ghế và số lượng của ' + remaining + ' hạng vé.'
          : 'Mở sơ đồ để kiểm tra khu vực và ghế.'
        : 'Lưu bản nháp để thiết lập sơ đồ cho suất này.';
  return { ...row, summary, hint, closed, sections };
}

function ShowList({
  rows,
  offline,
  active,
  select,
}: {
  rows: ReturnType<typeof showSummary>[];
  offline: boolean;
  active: ShowData;
  select: (id: string) => void;
}) {
  const ordered = [...rows].sort((a, b) =>
    (a.show.startAt || 'z').localeCompare(b.show.startAt || 'z')
  );
  const totals = { ga: 0, seat: 0, other: 0 };
  const available = rows.filter((s) => !s.closed);
  available.forEach(({ ga, seat, total }) => {
    totals.ga += ga;
    totals.seat += seat;
    totals.other += total - ga - seat;
  });
  return (
    <aside className="sch-list">
      <nav aria-label="Chọn suất diễn">
        {ordered.map((state, index) => {
          const { show } = state;
          const month = monthTitle(show);
          return (
            <div key={show.id}>
              {(!index || monthTitle(ordered[index - 1].show) !== month) && (
                <h2>
                  <CalendarDays />
                  {month}
                </h2>
              )}
              <button
                type="button"
                aria-current={active.id === show.id ? 'true' : undefined}
                onClick={() => select(show.id)}
              >
                <span className="sch-day">
                  {show.startAt.slice(8, 10) || '—'}
                  <small>
                    {show.startAt ? 'Thg ' + Number(show.startAt.slice(5, 7)) : '#' + (index + 1)}
                  </small>
                </span>
                <span className="sch-caption">
                  <strong>{showTime(show)}</strong>
                  <span>
                    {state.tickets.length} hạng · {state.total} vé
                  </span>
                  {(offline || state.closed) && (
                    <small className={state.ready && !state.closed ? 'sch-ok' : 'sch-warning'}>
                      {state.summary}
                    </small>
                  )}
                </span>
                <ChevronRight />
              </button>
            </div>
          );
        })}
      </nav>
      <div className="sch-totals">
        <h2>Tổng {available.length} suất</h2>
        <dl>
          <div>
            <dt>Đứng tự do (GA)</dt>
            <dd>{totals.ga} vé</dd>
          </div>
          <div>
            <dt>Ghế đánh số</dt>
            <dd>{totals.seat} vé</dd>
          </div>
          {totals.other > 0 && (
            <div>
              <dt>Chưa chọn chỗ</dt>
              <dd>{totals.other} vé</dd>
            </div>
          )}
          <div>
            <dt>Tổng cộng</dt>
            <dd>{totals.ga + totals.seat + totals.other} vé</dd>
          </div>
        </dl>
      </div>
    </aside>
  );
}

function SaleSummary({ tickets }: { tickets: TicketTypeData[] }) {
  const first = tickets[0];
  if (!first) return null;
  const sameSale = tickets.every(
    (t) => t.saleStartAt === first.saleStartAt && t.saleEndAt === first.saleEndAt
  );
  const sameMax = tickets.every((t) => t.maxPerOrder === first.maxPerOrder);
  return (
    <div className="sch-row sch-sales">
      <span>
        <CalendarRange />
        {sameSale
          ? 'Mở bán ' + timeText(first.saleStartAt, true) + ' – ' + timeText(first.saleEndAt, true)
          : 'Lịch bán theo từng hạng vé'}
      </span>
      <span>{sameMax ? 'Tối đa ' + first.maxPerOrder + ' vé/đơn' : 'Giới hạn theo hạng'}</span>
    </div>
  );
}

type Editor = { kind: 'copy' } | { kind: 'ticket'; ticket?: TicketTypeData };

export default function StepSchedule(props: StepScheduleProps) {
  const {
    initialShowId,
    shows,
    onChange,
    onOpenMapEditor,
    offline = true,
    canEditEvent = true,
    canEditTicketLinks = true,
    currency = DEFAULT_CURRENCY,
  } = props;
  const [selected, setLocalSelected] = useState(initialShowId);
  const setSelected = (id?: string) => {
    setLocalSelected(id);
    props.onSelectShow?.(id);
  };
  const [editor, setEditor] = useState<Editor>();
  const confirm = useConfirm();
  const id = useId();
  const active =
    (selected && shows.find((s) => s.id === selected || s.backendId === selected)) || shows[0];
  const rows = shows.map((s) => showSummary(s, props));
  const map = rows.find((row) => row.show === active);
  const sections = map?.sections ?? [];
  const upcoming = rows.filter((row) => !row.closed);
  const validTime = active && Date.parse(active.endAt) > Date.parse(active.startAt);
  const closed = map?.closed;
  const update = (patch: Partial<ShowData>) =>
    onChange(shows.map((s) => (s === active ? { ...s, ...patch } : s)));
  const openMap = () => onOpenMapEditor?.(active.backendId || active.id);
  // Ticket writes increment the show's config revision. Only the map editor
  // can update the draft to that revision without losing its pending changes.
  const editInMap = Boolean(active?.hasMapDraft && onOpenMapEditor);
  const mapAction = map && onOpenMapEditor && !closed && (
    <div className="sch-row sch-map">
      <div>
        <h3>Sơ đồ suất {dateText(active.startAt, true)}</h3>
        <p id={id + 'map-hint'}>{map.hint}</p>
      </div>
      <button
        type="button"
        className="sch-button"
        onClick={openMap}
        disabled={!validTime}
        title="Lưu nháp và mở sơ đồ suất đang chọn"
      >
        <MapIcon />
        {editInMap ? 'Tiếp tục sơ đồ' : map.hasMap ? 'Mở sơ đồ' : 'Tạo sơ đồ'}
      </button>
    </div>
  );
  const add = () => {
    const show = { id: crypto.randomUUID(), startAt: '', endAt: '', ticketTypes: [] };
    onChange([...shows, show]);
    setSelected(show.id);
    requestAnimationFrame(() => document.getElementById(id + 'startAt')?.focus());
  };
  const removeShow = async () => {
    if (active.backendId) return;
    if (
      active.ticketTypes.length &&
      !(await confirm({
        title: 'Xóa suất diễn này?',
        description:
          'Thao tác này cũng xóa ' + active.ticketTypes.length + ' hạng vé chưa lưu của suất diễn.',
        confirmLabel: 'Xóa suất diễn',
        cancelLabel: 'Giữ lại',
        tone: 'danger',
      }))
    )
      return;
    onChange(shows.filter((s) => s !== active));
    setSelected(undefined);
  };
  const removeTicket = async (ticket: TicketTypeData) => {
    if (ticket.backendId) return;
    if (
      await confirm({
        title: 'Xóa hạng vé này?',
        description: 'Hạng vé “' + ticket.name + '” sẽ bị xóa khỏi suất diễn.',
        confirmLabel: 'Xóa hạng vé',
        cancelLabel: 'Giữ lại',
        tone: 'danger',
      })
    ) {
      update({ ticketTypes: active.ticketTypes.filter((t) => t.id !== ticket.id) });
    }
  };
  const saveTicket = (ticket: TicketTypeData) => {
    update({
      ticketTypes: active.ticketTypes.some((t) => t.id === ticket.id)
        ? active.ticketTypes.map((t) => (t.id === ticket.id ? ticket : t))
        : [...active.ticketTypes, ticket],
    });
    setEditor(undefined);
  };
  return (
    <section className="ew-schedule">
      <div className="sch-row sch-heading">
        <div>
          <h1 tabIndex={-1}>Suất diễn &amp; hạng vé</h1>
          <p role="status">
            {upcoming.length} suất diễn <span>·</span> {upcoming.reduce((n, s) => n + s.total, 0)}{' '}
            vé <span>·</span> {timeZoneLabel}
          </p>
        </div>
        <button type="button" className="sch-button" onClick={add} disabled={!canEditEvent}>
          <Plus /> Thêm suất diễn
        </button>
      </div>
      {!active ? (
        <div className="sch-empty">
          <CalendarDays />
          <h2>Chưa có suất diễn</h2>
          <p>Thêm ngày và giờ diễn đầu tiên để thiết lập các hạng vé.</p>
        </div>
      ) : (
        <div className="sch-layout">
          <ShowList rows={rows} offline={offline} active={active} select={setSelected} />
          <div className="sch-detail" key={active.id}>
            <div className="sch-row sch-date-title">
              <div>
                <h2>{dayTitle(active)}</h2>
                <p>
                  <Clock /> {showTime(active)}
                </p>
              </div>
              <div className="sch-actions">
                <button
                  type="button"
                  className="sch-button"
                  disabled={!canEditEvent || !validTime}
                  onClick={() => setEditor({ kind: 'copy' })}
                >
                  <Copy />
                  Nhân bản suất
                </button>
                <button
                  type="button"
                  className="sch-button sch-icon"
                  title={
                    active.backendId
                      ? 'Suất diễn đã lưu trên hệ thống không thể xóa'
                      : 'Xóa suất diễn'
                  }
                  aria-label="Xóa suất diễn"
                  disabled={!canEditEvent || !!active.backendId}
                  onClick={() => void removeShow()}
                >
                  <Trash2 />
                </button>
              </div>
            </div>
            {active.backendId ? (
              <div className="sch-row sch-lock">
                <p>
                  <LockKeyhole />
                  Giờ diễn đã lưu.{onOpenMapEditor && !closed ? ' Mở quản lý suất để đổi giờ.' : ''}
                </p>
                {onOpenMapEditor && !closed && (
                  <button type="button" onClick={openMap}>
                    Quản lý suất <ArrowUpRight />
                  </button>
                )}
              </div>
            ) : (
              <>
                <div className="sch-dates">
                  {(['startAt', 'endAt'] as const).map((key) => (
                    <div key={key}>
                      <label htmlFor={id + key}>
                        {key === 'startAt' ? 'Thời gian bắt đầu' : 'Thời gian kết thúc'}
                      </label>
                      <input
                        id={id + key}
                        name={key}
                        type="datetime-local"
                        required
                        disabled={!canEditEvent}
                        value={active[key]}
                        onChange={(e) => update({ [key]: e.target.value })}
                      />
                    </div>
                  ))}
                </div>
                <p className="sch-warning sch-new">
                  <Info />
                  {active.startAt && active.endAt && !validTime
                    ? 'Thời gian kết thúc phải sau thời gian bắt đầu.'
                    : 'Kiểm tra giờ diễn trước khi lưu. Sau đó giờ diễn sẽ bị khóa ở bước này.'}
                </p>
              </>
            )}
            {editInMap && mapAction}
            <div className="sch-row sch-ticket-title">
              <h3>{active.ticketTypes.length} hạng vé</h3>
              <button
                type="button"
                onClick={() => setEditor({ kind: 'ticket' })}
                disabled={!canEditEvent || closed || editInMap}
                aria-describedby={editInMap ? id + 'map-hint' : undefined}
              >
                <Plus />
                Thêm hạng vé
              </button>
            </div>
            {!active.ticketTypes.length ? (
              <p className="sch-empty-tickets">Chưa có hạng vé cho suất này.</p>
            ) : (
              <table className="sch-table">
                <caption className="sr-only">Hạng vé suất {dateText(active.startAt)}</caption>
                <thead>
                  <tr>
                    <th scope="col">Hạng vé</th>
                    <th scope="col">Loại chỗ</th>
                    <th scope="col">Giá vé</th>
                    <th scope="col">Số lượng</th>
                    <th scope="col">
                      <span className="sr-only">Thao tác</span>
                    </th>
                  </tr>
                </thead>
                <tbody>
                  {active.ticketTypes.map((t, index) => {
                    const kind = ticketKind(t, sections);
                    const section = sections.find((s) => s.id === t.seatMapSectionId);
                    return (
                      <tr key={t.id}>
                        <th scope="row">
                          <span>
                            <i
                              style={{
                                backgroundColor:
                                  section?.color ||
                                  ['#50d8b2', '#fac05a', '#84baff', '#b694fa'][index % 4],
                              }}
                            />
                            {t.name}
                            {t.status === 3 && ' (Đã đóng)'}
                          </span>
                        </th>
                        <td>
                          {kind ? kindLabels[kind] : 'Chưa chọn'}
                          {section && <small>{section.name}</small>}
                        </td>
                        <td>{formatTicketPrice(t.price, currency)}</td>
                        <td>
                          {t.capacity}
                          <span> vé</span>
                        </td>
                        <td>
                          <div className="sch-actions">
                            <button
                              className="sch-icon"
                              type="button"
                              aria-label={'Chỉnh sửa vé ' + t.name}
                              title="Chỉnh sửa vé"
                              disabled={
                                !canEditTicketLinks || closed || t.status === 3 || editInMap
                              }
                              aria-describedby={editInMap ? id + 'map-hint' : undefined}
                              onClick={() => setEditor({ kind: 'ticket', ticket: t })}
                            >
                              <Pencil />
                            </button>
                            {!t.backendId && (
                              <button
                                className="sch-icon"
                                type="button"
                                aria-label={'Xóa hạng vé ' + t.name}
                                disabled={!canEditEvent || closed}
                                onClick={() => void removeTicket(t)}
                              >
                                <Trash2 />
                              </button>
                            )}
                          </div>
                        </td>
                      </tr>
                    );
                  })}
                </tbody>
              </table>
            )}
            <SaleSummary tickets={active.ticketTypes} />
            {!editInMap && mapAction}
          </div>
          {editor?.kind === 'copy' && (
            <DuplicateDialog
              source={active}
              shows={shows}
              sections={sections}
              onCancel={() => setEditor(undefined)}
              onCreate={(copies) => {
                onChange([...shows, ...copies]);
                setEditor(undefined);
              }}
            />
          )}
          {editor?.kind === 'ticket' && (
            <TicketDialog
              show={active}
              ticket={editor.ticket}
              sections={sections}
              offline={offline}
              canEditEvent={canEditEvent}
              canEditTicketLinks={canEditTicketLinks}
              currency={currency}
              onUploadTicketImage={props.onUploadTicketImage}
              uploadingTicket={props.uploadingTicket}
              onCancel={() => setEditor(undefined)}
              onSave={saveTicket}
            />
          )}
        </div>
      )}
    </section>
  );
}
