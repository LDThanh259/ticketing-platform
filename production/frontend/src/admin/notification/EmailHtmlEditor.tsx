import { useCallback, useState } from 'react';
import { Modal } from '../ui';
import { AdminButton, AdminTextArea } from '../ui/arc';
import './email-html-editor.css';

const PREVIEW_CSP =
  "default-src 'none'; img-src https: data:; style-src 'unsafe-inline'; font-src data:; base-uri 'none'; form-action 'none'; frame-src 'none'; object-src 'none'";

export function EmailHtmlPreview({
  html,
  title = 'Xem trước email HTML',
}: {
  html: string;
  title?: string;
}) {
  return (
    <iframe
      className="ntf-html-preview"
      title={title}
      sandbox=""
      referrerPolicy="no-referrer"
      srcDoc={`<!doctype html><html><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><meta http-equiv="Content-Security-Policy" content="${PREVIEW_CSP}"><style>body{font:14px/1.5 Arial,sans-serif;color:#20242a;margin:16px;overflow-wrap:anywhere}img{max-width:100%;height:auto}</style></head><body>${html || '<p style="color:#737b86">Chưa có nội dung HTML</p>'}</body></html>`}
    />
  );
}

export function EmailHtmlPreviewButton({
  html,
  label = 'Xem trước email',
  title = 'Xem trước email HTML',
}: {
  html: string;
  label?: string;
  title?: string;
}) {
  const [open, setOpen] = useState(false);
  const close = useCallback(() => setOpen(false), []);

  return (
    <>
      <AdminButton
        variant="secondary"
        type="button"
        className="ntf-html-preview-toggle"
        aria-haspopup="dialog"
        onClick={() => setOpen(true)}
      >
        {label}
      </AdminButton>
      <Modal
        open={open}
        onClose={close}
        title={title}
        size="wide"
        footer={
          <AdminButton variant="secondary" type="button" onClick={close}>
            Đóng
          </AdminButton>
        }
      >
        <EmailHtmlPreview html={html} title={`${title}: nội dung`} />
      </Modal>
    </>
  );
}

export function EmailHtmlEditor({
  id,
  label,
  value,
  onChange,
  errorId,
  invalid = false,
}: {
  id: string;
  label: string;
  value: string;
  onChange: (value: string) => void;
  errorId?: string;
  invalid?: boolean;
}) {
  return (
    <div>
      <div className="ntf-html-editor-heading">
        <span>{label}</span>
        <EmailHtmlPreviewButton html={value} title={`${label}: bản xem trước`} />
      </div>
      <AdminTextArea
        id={id}
        label={label}
        rows={8}
        value={value}
        onChange={(event) => onChange(event.target.value)}
        spellCheck={false}
        aria-invalid={invalid || undefined}
        aria-describedby={invalid ? errorId : undefined}
        description="Nhập nội dung email bằng HTML. Bản xem trước không gửi email hay tải script."
      />
    </div>
  );
}
