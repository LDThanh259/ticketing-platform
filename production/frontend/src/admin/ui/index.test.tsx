import { useRef, useState } from 'react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen } from '@testing-library/react';
import { Field, Modal, Pagination, StatusBadge, hintId } from './index';

describe('Pagination', () => {
  it('đánh dấu trang hiện tại và gọi onChange khi bấm số trang', () => {
    const onChange = vi.fn();
    render(<Pagination page={2} pageCount={5} onChange={onChange} />);

    expect(screen.getByRole('button', { name: '2' })).toHaveAttribute('aria-current', 'page');
    fireEvent.click(screen.getByRole('button', { name: '3' }));
    expect(onChange).toHaveBeenCalledWith(3);
  });

  it('không nở ra hàng trăm nút: cửa sổ số có dấu ba chấm', () => {
    render(<Pagination page={10} pageCount={50} onChange={() => {}} />);
    // 1 … 9 10 11 … 50 — không phải 50 nút.
    expect(screen.getAllByRole('button').length).toBeLessThan(12);
    expect(screen.getAllByText('…').length).toBeGreaterThan(0);
  });

  it('chỉ hiện tóm tắt khi có một trang', () => {
    render(<Pagination page={1} pageCount={1} onChange={() => {}} summary="12 đơn" />);
    expect(screen.queryByRole('navigation')).not.toBeInTheDocument();
    expect(screen.getByText('12 đơn')).toBeInTheDocument();
  });
});

describe('StatusBadge', () => {
  it('mang tone thành data-tone để CSS chọn màu', () => {
    render(<StatusBadge tone="warning">Chờ duyệt</StatusBadge>);
    expect(screen.getByText('Chờ duyệt')).toHaveAttribute('data-tone', 'warning');
  });
});

describe('Field', () => {
  it('gắn hint với control qua aria-describedby', () => {
    render(
      <Field label="Tiền tệ" htmlFor="currency" hint="Cách nhau bởi dấu phẩy">
        <input id="currency" aria-describedby={hintId('currency')} />
      </Field>
    );

    const input = screen.getByLabelText('Tiền tệ');
    const hint = screen.getByText('Cách nhau bởi dấu phẩy');
    expect(hint.id).toBe('currency-hint');
    expect(input).toHaveAttribute('aria-describedby', 'currency-hint');
  });

  it('hiện lỗi cạnh field, không chỉ ở banner đầu trang', () => {
    render(
      <Field label="Tiền tệ" htmlFor="currency" error="Không đúng định dạng">
        <input id="currency" aria-invalid />
      </Field>
    );
    expect(screen.getByRole('alert')).toHaveTextContent('Không đúng định dạng');
  });
});

describe('Modal', () => {
  afterEach(() => vi.restoreAllMocks());

  it('opens a native modal and routes native Escape cancellation through onClose', () => {
    const onClose = vi.fn();
    const showModal = vi.spyOn(HTMLDialogElement.prototype, 'showModal');
    const close = vi.spyOn(HTMLDialogElement.prototype, 'close');
    const { rerender } = render(
      <Modal open onClose={onClose} title="Phê duyệt sự kiện">
        <p>Nội dung</p>
      </Modal>
    );

    const dialog = screen.getByRole('dialog');
    expect(dialog.tagName).toBe('DIALOG');
    expect(showModal).toHaveBeenCalledTimes(1);
    expect(dialog).not.toHaveAttribute('aria-modal');
    expect(dialog).toHaveAccessibleName('Phê duyệt sự kiện');

    fireEvent(dialog, new Event('cancel', { cancelable: true }));
    expect(onClose).toHaveBeenCalledTimes(1);

    rerender(
      <Modal open={false} onClose={onClose} title="Phê duyệt sự kiện">
        <p>Nội dung</p>
      </Modal>
    );
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(close).toHaveBeenCalledTimes(1);
  });

  it('Escape closes only the topmost modal when an email preview is open in a dialog', () => {
    const closeParent = vi.fn();
    const closePreview = vi.fn();
    render(
      <Modal open onClose={closeParent} title="Mẫu thông báo">
        <Modal open onClose={closePreview} title="Xem trước email">
          <p>Nội dung email</p>
        </Modal>
      </Modal>
    );

    fireEvent(
      screen.getByRole('dialog', { name: 'Xem trước email' }),
      new Event('cancel', { cancelable: true })
    );

    expect(closePreview).toHaveBeenCalledTimes(1);
    expect(closeParent).not.toHaveBeenCalled();
  });

  it('closes natively before unmounting so the browser can return focus to the invoker', () => {
    const close = vi.spyOn(HTMLDialogElement.prototype, 'close');
    function Harness() {
      const [open, setOpen] = useState(false);
      return (
        <>
          <button type="button" onClick={() => setOpen(true)}>
            Mở hộp thoại
          </button>
          <Modal open={open} onClose={() => setOpen(false)} title="Xác nhận">
            <button type="button">Đồng ý</button>
          </Modal>
        </>
      );
    }

    render(<Harness />);
    const trigger = screen.getByRole('button', { name: 'Mở hộp thoại' });
    // jsdom không tự focus nút khi click như trình duyệt thật.
    trigger.focus();
    fireEvent.click(trigger);
    expect(screen.getByRole('dialog')).toBeInTheDocument();

    fireEvent(screen.getByRole('dialog'), new Event('cancel', { cancelable: true }));
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(close).toHaveBeenCalledTimes(1);
  });

  it('chooses the safe Cancel control for native initial focus', () => {
    let focusedControl: Element | null = null;
    vi.spyOn(HTMLDialogElement.prototype, 'showModal').mockImplementation(function (
      this: HTMLDialogElement
    ) {
      focusedControl = this.querySelector('[autofocus]');
      this.open = true;
    });
    render(
      <Modal open onClose={() => {}} title="Xóa quyền?" initialFocus="#cancel-delete">
        <button type="button" ref={(node) => node?.setAttribute('autofocus', '')}>
          Xóa quyền
        </button>
        <button type="button" id="cancel-delete">
          Hủy
        </button>
      </Modal>
    );
    expect(focusedControl).toBe(screen.getByRole('button', { name: 'Hủy' }));
    expect(screen.getByRole('button', { name: 'Xóa quyền' })).toHaveAttribute('autofocus');
  });

  it('accepts an initial focus ref and does not reset focus when callbacks rerender', () => {
    let focusedControl: Element | null = null;
    const showModal = vi
      .spyOn(HTMLDialogElement.prototype, 'showModal')
      .mockImplementation(function (this: HTMLDialogElement) {
        focusedControl = this.querySelector('[autofocus]');
        this.open = true;
      });
    function Harness({ onClose }: { onClose: () => void }) {
      const cancelRef = useRef<HTMLButtonElement>(null);
      return (
        <Modal open onClose={onClose} title="Xóa quyền?" initialFocus={cancelRef}>
          <button type="button" ref={cancelRef}>
            Hủy
          </button>
        </Modal>
      );
    }
    const { rerender } = render(<Harness onClose={() => {}} />);
    expect(focusedControl).toBe(screen.getByRole('button', { name: 'Hủy' }));
    rerender(<Harness onClose={() => {}} />);
    expect(showModal).toHaveBeenCalledTimes(1);
  });

  it('keeps a dirty form open when onClose needs confirmation', () => {
    const onClose = vi.fn();
    render(
      <Modal open onClose={onClose} title="Bản nháp">
        <input aria-label="Nội dung" />
      </Modal>
    );
    const dialog = screen.getByRole('dialog');
    const event = new Event('cancel', { cancelable: true });
    fireEvent(dialog, event);

    expect(event.defaultPrevented).toBe(true);
    expect(onClose).toHaveBeenCalledTimes(1);
    expect(dialog).toHaveAttribute('open');
  });

  it('synchronizes a native close with the controlled state without duplicate cleanup callbacks', () => {
    const onClose = vi.fn();
    const { rerender } = render(
      <Modal open onClose={onClose} title="Chi tiết">
        <p>Nội dung</p>
      </Modal>
    );
    const dialog = screen.getByRole('dialog');
    fireEvent(dialog, new Event('close'));
    expect(onClose).toHaveBeenCalledTimes(1);
    rerender(
      <Modal open={false} onClose={onClose} title="Chi tiết">
        <p>Nội dung</p>
      </Modal>
    );
    fireEvent(dialog, new Event('close'));
    expect(onClose).toHaveBeenCalledTimes(1);
  });

  it('light dismiss fallback requires both pointer press and release outside the panel', () => {
    const onClose = vi.fn();
    render(
      <Modal open onClose={onClose} title="Chi tiết">
        <p>Nội dung</p>
      </Modal>
    );
    const dialog = screen.getByRole('dialog');
    vi.spyOn(dialog, 'getBoundingClientRect').mockReturnValue({
      left: 10,
      right: 110,
      top: 10,
      bottom: 110,
      width: 100,
      height: 100,
      x: 10,
      y: 10,
      toJSON: () => ({}),
    });
    const point = (type: string, x: number, y: number) =>
      fireEvent(dialog, new MouseEvent(type, { bubbles: true, clientX: x, clientY: y }));

    point('pointerdown', 50, 50);
    point('pointerup', 0, 0);
    expect(onClose).not.toHaveBeenCalled();
    point('pointerdown', 0, 0);
    point('pointerup', 50, 50);
    expect(onClose).not.toHaveBeenCalled();
    point('pointerdown', 0, 0);
    point('pointerup', 0, 0);
    expect(onClose).toHaveBeenCalledTimes(1);
  });
});
