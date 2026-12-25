import { useEffect, useId, useRef, useState } from 'react';
import { Check, CircleAlert, CircleCheck, Copy, Info, X } from 'lucide-react';
import type { SaveShowConfigurationResult } from '../shared/catalogApi';
import { formatInEventZone } from '../shared/eventTime';
import {
  activeTickets,
  assessTarget,
  copyErrorText,
  hasShowMap,
  loadCopyContext,
  saveCopy,
} from './showMapCopy';
import './showMapCopy.css';

interface CopyShowMapDialogProps {
  eventId: string;
  sourceShowId: string;
  timeZone?: string;
  draftShowIds?: string[];
  onClose: () => void;
  onSaved: (results: SaveShowConfigurationResult[]) => void;
}

type CopyContext = Awaited<ReturnType<typeof loadCopyContext>>;

export function CopyShowMapDialog({
  eventId,
  sourceShowId,
  draftShowIds = [],
  timeZone = Intl.DateTimeFormat().resolvedOptions().timeZone,
  onClose,
  onSaved,
}: CopyShowMapDialogProps) {
  const title = useId();
  const dialog = useRef<HTMLDialogElement>(null);
  const run = useRef<AbortController>();
  const [context, setContext] = useState<CopyContext>();
  const [error, setError] = useState('');
  const [link, setLink] = useState(true);
  const [excluded, setExcluded] = useState<string[]>([]);
  const [busy, setBusy] = useState(false);
  const [results, setResults] = useState<SaveShowConfigurationResult[]>([]);
  const [errors, setErrors] = useState<Record<string, string>>({});
  const finished = results.length + Object.keys(errors).length > 0 && !busy;

  useEffect(() => {
    const element = dialog.current!;
    const controller = new AbortController();
    run.current = controller;
    element.showModal();
    setContext(undefined);
    setError('');
    setResults([]);
    setErrors({});
    setExcluded([]);
    setBusy(false);
    loadCopyContext(eventId, sourceShowId, controller.signal)
      .then((data) => {
        if (!controller.signal.aborted) setContext(data);
      })
      .catch((reason) => {
        if (!controller.signal.aborted) setError(copyErrorText(reason));
      });
    return () => {
      controller.abort();
      element.close();
    };
  }, [eventId, sourceShowId]);

  const source = context?.source;
  const targets =
    context?.targets.map((show) =>
      assessTarget(
        context.source,
        show,
        link,
        context.drafts.has(show.showId) || draftShowIds.includes(show.showId)
      )
    ) ?? [];
  const selected = targets.filter((t) => !t.reason && !excluded.includes(t.show.showId));
  const date = (iso: string, year = false) => {
    const full = formatInEventZone(iso, timeZone, {
      day: '2-digit',
      month: '2-digit',
      year: 'numeric',
    });
    return year ? full : full.slice(0, 5);
  };
  const time = (iso: string) =>
    formatInEventZone(iso, timeZone, { hour: '2-digit', minute: '2-digit' });
  const seatCount =
    source?.map.sections.reduce((sum, s) => sum + (s.type === 1 ? s.seatCount : 0), 0) ?? 0;
  const ga = source
    ? activeTickets(source.show).reduce(
        (sum, t) =>
          sum +
          (source.map.sections.some((s) => s.id === t.seatMapSectionId && s.type === 1)
            ? 0
            : t.capacity),
        0
      )
    : 0;

  function close() {
    if (busy) return;
    dialog.current?.close();
    if (results.length) onSaved(results);
    onClose();
  }

  async function copy() {
    const signal = run.current?.signal;
    if (!source || !signal || !selected.length || busy || finished) return;
    setBusy(true);
    const saved: SaveShowConfigurationResult[] = [];
    const failures: Record<string, string> = {};
    // A user may leave the dialog open while someone else edits the source
    // or saves a target draft. Re-read those changes before the first write.
    let fresh: CopyContext;
    try {
      fresh = await loadCopyContext(eventId, sourceShowId, signal);
      if (signal.aborted) return;
      const now = fresh.source.show;
      if (
        now.configRevision !== source.show.configRevision ||
        now.showMapRevision !== source.show.showMapRevision ||
        now.mapVersionId !== source.show.mapVersionId ||
        fresh.source.map.venueId !== source.map.venueId
      ) {
        setError('Suất gốc đã thay đổi. Mở lại để kiểm tra sơ đồ mới.');
        setContext(undefined);
        setBusy(false);
        return;
      }
    } catch (reason) {
      if (signal.aborted) return;
      setError(copyErrorText(reason));
      setContext(undefined);
      setBusy(false);
      return;
    }
    for (const target of selected) {
      if (signal.aborted) return;
      const current = fresh.targets.find((s) => s.showId === target.show.showId);
      if (
        !current ||
        fresh.drafts.has(current.showId) ||
        hasShowMap(current) ||
        current.configRevision !== target.show.configRevision ||
        current.startAt !== target.show.startAt
      ) {
        failures[target.show.showId] = 'Suất nhận đã thay đổi. Giữ nguyên dữ liệu hiện tại.';
        setErrors({ ...failures });
        continue;
      }
      try {
        saved.push(await saveCopy(source, target, signal));
        if (signal.aborted) return;
        setResults([...saved]);
      } catch (reason) {
        if (signal.aborted) return;
        failures[target.show.showId] = copyErrorText(reason);
        setErrors({ ...failures });
      }
    }
    setBusy(false);
    if (saved.length === selected.length) {
      dialog.current?.close();
      onSaved(saved);
      onClose();
    }
  }

  return (
    <dialog
      className="copy-map"
      ref={dialog}
      aria-labelledby={title}
      onCancel={(event) => {
        event.preventDefault();
        close();
      }}
    >
      <header>
        <h1 id={title}>Sao chép sơ đồ sang suất khác</h1>
        <button type="button" aria-label="Đóng" disabled={busy} onClick={close}>
          <X aria-hidden="true" />
        </button>
      </header>
      <div className="copy-body">
        {error && <p role="alert">{error}</p>}
        {!error && !source && <p role="status">Đang kiểm tra các suất diễn…</p>}
        {source && (
          <>
            <p>
              Giữ nguyên giá và lịch bán của từng suất. Chỉ sao chép bố cục và cách gắn hạng vé đã
              chọn.
            </p>
            <div className="copy-source">
              <span aria-hidden="true">
                {date(source.show.startAt).split('/')[0]}
                <small>Thg {Number(date(source.show.startAt).split('/')[1])}</small>
              </span>
              <div>
                <strong>
                  Từ suất {date(source.show.startAt, true)} · {time(source.show.startAt)}
                </strong>
                <small>
                  {source.map.sections.length} khu vực · {ga} vé GA · {seatCount} ghế đánh số
                </small>
              </div>
              <span className="copy-ok">
                <Check aria-hidden="true" /> Đã lưu
              </span>
            </div>
            <label className="copy-mode">
              <input
                type="checkbox"
                checked={link}
                disabled={busy || finished}
                onChange={(e) => setLink(e.target.checked)}
              />
              Gắn hạng vé trùng tên, loại chỗ và số lượng
            </label>
            <div className="copy-title">
              <h2>Suất nhận sơ đồ</h2>
              <span>
                Đã chọn {selected.length}/{targets.length}
              </span>
            </div>
            {targets.map(({ show, capacity, reason, status }) => {
              const id = show.showId;
              const saved = results.some((r) => r.showId === id);
              const failure = errors[id];
              const warning = failure || reason;
              return (
                <label key={id} className="copy-target">
                  <input
                    type="checkbox"
                    disabled={!!reason || busy || finished}
                    checked={!reason && !excluded.includes(id)}
                    onChange={(e) =>
                      setExcluded(
                        e.target.checked
                          ? excluded.filter((value) => value !== id)
                          : [...excluded, id]
                      )
                    }
                  />
                  <span>
                    <strong>
                      {formatInEventZone(show.startAt, timeZone, { weekday: 'long' })},{' '}
                      {date(show.startAt, true)} · {time(show.startAt)}
                    </strong>
                    <small>
                      {saved || hasShowMap(show) ? 'Đã có sơ đồ' : 'Chưa có sơ đồ'} · {capacity} vé
                    </small>
                  </span>
                  <span className={warning ? 'copy-warn' : 'copy-ok'}>
                    {warning ? (
                      <CircleAlert aria-hidden="true" />
                    ) : (
                      <CircleCheck aria-hidden="true" />
                    )}
                    {failure ? 'Cần kiểm tra' : saved ? 'Đã lưu' : status}
                  </span>
                  {warning && <small className="copy-warn">{warning}</small>}
                </label>
              );
            })}
            <p role="status" className="copy-note">
              <Info aria-hidden="true" />
              {busy
                ? `Đang sao chép. Đã lưu ${results.length}/${selected.length} suất.`
                : finished
                  ? `Đã xác nhận ${results.length}/${selected.length} suất. Kiểm tra lại các suất còn lỗi.`
                  : !targets.length
                    ? 'Thêm suất diễn khác trước khi sao chép.'
                    : link
                      ? 'Giữ nguyên các sơ đồ đã có. Vé chưa cấu hình sẽ dùng loại chỗ của suất gốc.'
                      : 'Chỉ sao chép bố cục vào suất trống. Bạn sẽ gắn hạng vé sau.'}
            </p>
          </>
        )}
      </div>
      <footer>
        <button type="button" disabled={busy} onClick={close}>
          {finished || error ? 'Quay lại' : 'Hủy'}
        </button>
        {source && !finished && (
          <button
            className="copy-submit"
            type="button"
            disabled={busy || !selected.length}
            onClick={copy}
          >
            <Copy aria-hidden="true" />
            {busy
              ? 'Đang sao chép…'
              : selected.length === 1
                ? `Chỉ sao chép vào ${date(selected[0].show.startAt)}`
                : selected.length
                  ? `Sao chép vào ${selected.length} suất`
                  : 'Chọn suất để sao chép'}
          </button>
        )}
      </footer>
    </dialog>
  );
}
