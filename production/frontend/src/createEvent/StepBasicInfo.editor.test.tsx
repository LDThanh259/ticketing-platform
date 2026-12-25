import { fireEvent, render, waitFor } from '@testing-library/react';
import { expect, it, vi } from 'vitest';
import StepBasicInfo, { type BasicInfoData } from './StepBasicInfo';

const basicInfo: BasicInfoData = {
  title: 'Test event', category: '', description: '', mode: 'Online',
  venueName: '', province: '', district: '', ward: '', addressDetail: '',
  organizerName: '', organizerInfo: '', currency: 'USD',
};

it('loads existing rich text without echoing a description update and respects read-only mode', async () => {
  const onChange = vi.fn();
  const props = { data: basicInfo, onChange, onUpload: vi.fn(), uploadingType: null };
  const { container, rerender } = render(<StepBasicInfo {...props} />);
  await waitFor(() => expect(container.querySelector('.tiptap')).toBeInTheDocument(), { timeout: 4000 });
  onChange.mockClear();

  const description = '<p><strong>Bold</strong> <u>Underline</u></p><ul><li><p>Ticket</p></li></ul>';
  rerender(<StepBasicInfo {...props} data={{ ...basicInfo, description }} />);
  await waitFor(() => expect(container.querySelector('.tiptap')?.innerHTML).toBe(description));
  expect(onChange).not.toHaveBeenCalled();

  rerender(<StepBasicInfo {...props} data={{ ...basicInfo, description }} readOnly />);
  await waitFor(() => expect(container.querySelector('.tiptap')).toHaveAttribute('contenteditable', 'false'));
  expect(container.querySelector('.tiptap')?.innerHTML).toBe(description);
});

it('emits edited HTML from the real editor', async () => {
  const onChange = vi.fn();
  const { container } = render(<StepBasicInfo data={basicInfo} onChange={onChange} onUpload={vi.fn()} uploadingType={null} />);
  await waitFor(() => expect(container.querySelector('.tiptap')).toBeInTheDocument(), { timeout: 4000 });
  onChange.mockClear();

  const editor = container.querySelector<HTMLElement>('.tiptap')!;
  editor.innerHTML = '<p>Updated event description</p>';
  fireEvent.input(editor, { inputType: 'insertText', data: 'Updated event description' });
  await waitFor(() => expect(onChange).toHaveBeenCalledWith({ description: '<p>Updated event description</p>' }));
});
