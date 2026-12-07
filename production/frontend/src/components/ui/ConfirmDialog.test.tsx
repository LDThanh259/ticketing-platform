import { useState } from 'react';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { describe, expect, it } from 'vitest';
import { ConfirmProvider, useConfirm } from './ConfirmDialog';

function Harness() {
  const confirm = useConfirm();
  const [result, setResult] = useState('Chưa xác nhận');
  return (
    <>
      <button
        onClick={async () =>
          setResult(
            (await confirm({
              title: 'Gỡ thành viên?',
              description: 'Thành viên sẽ mất quyền tổ chức.',
              tone: 'danger',
            }))
              ? 'Đã gỡ'
              : 'Đã hủy'
          )
        }
      >
        Gỡ thành viên
      </button>
      <p role="status">{result}</p>
    </>
  );
}

describe('ConfirmProvider themes', () => {
  it('uses workspace colors for an Admin request and keeps Cancel as the safe action', async () => {
    render(
      <ConfirmProvider>
        <div className="admin-layout admin-theme-workspace">
          <Harness />
        </div>
      </ConfirmProvider>
    );
    fireEvent.click(screen.getByRole('button', { name: 'Gỡ thành viên' }));
    const dialog = screen.getByRole('alertdialog', { name: 'Gỡ thành viên?' });
    expect(dialog).toHaveClass('workspace-confirm-dialog');
    fireEvent.click(screen.getByRole('button', { name: 'Quay lại' }));
    await waitFor(() => expect(screen.getByRole('status')).toHaveTextContent('Đã hủy'));
  });

  it('retains the existing appearance outside Admin workspace', async () => {
    render(
      <ConfirmProvider>
        <div className="organizer-layout">
          <Harness />
        </div>
      </ConfirmProvider>
    );
    fireEvent.click(screen.getByRole('button', { name: 'Gỡ thành viên' }));
    expect(screen.getByRole('alertdialog')).not.toHaveClass('workspace-confirm-dialog');
    fireEvent.click(screen.getByRole('button', { name: 'Xác nhận' }));
    await waitFor(() => expect(screen.getByRole('status')).toHaveTextContent('Đã gỡ'));
  });
});
