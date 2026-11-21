import { useState } from 'react';
import { describe, expect, it, vi } from 'vitest';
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
  it('mở bằng role=dialog + aria-modal, Esc thì đóng', () => {
    const onClose = vi.fn();
    const { rerender } = render(
      <Modal open onClose={onClose} title="Phê duyệt sự kiện">
        <p>Nội dung</p>
      </Modal>
    );

    const dialog = screen.getByRole('dialog');
    expect(dialog).toHaveAttribute('aria-modal', 'true');
    expect(dialog).toHaveAccessibleName('Phê duyệt sự kiện');

    fireEvent.keyDown(document, { key: 'Escape' });
    expect(onClose).toHaveBeenCalled();

    rerender(
      <Modal open={false} onClose={onClose} title="Phê duyệt sự kiện">
        <p>Nội dung</p>
      </Modal>
    );
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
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

    fireEvent.keyDown(document, { key: 'Escape' });

    expect(closePreview).toHaveBeenCalledTimes(1);
    expect(closeParent).not.toHaveBeenCalled();
  });

  it('trả focus về nút đã mở hộp thoại', () => {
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

    fireEvent.keyDown(document, { key: 'Escape' });
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(trigger).toHaveFocus();
  });

  it('giữ Tab bên trong hộp thoại', () => {
    render(
      <Modal open onClose={() => {}} title="Xác nhận">
        <button type="button">Đồng ý</button>
        <button type="button">Hủy</button>
      </Modal>
    );

    const close = screen.getByRole('button', { name: 'Đóng' });
    const cancel = screen.getByRole('button', { name: 'Hủy' });

    // Tab ở phần tử cuối phải quay về phần tử đầu tiên.
    cancel.focus();
    fireEvent.keyDown(document, { key: 'Tab' });
    expect(close).toHaveFocus();

    // Shift+Tab ở phần tử đầu phải quay về phần tử cuối.
    fireEvent.keyDown(document, { key: 'Tab', shiftKey: true });
    expect(cancel).toHaveFocus();
  });
});
