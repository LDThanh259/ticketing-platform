import { fireEvent, within } from '@testing-library/react';
import { screen } from '@testing-library/dom';

/**
 * Chọn option trong Arc (Radix) Select từ test.
 *
 * Pointer events không mở được Radix Select trong jsdom (kích thước/pointer
 * capture không tồn tại), nên đi đường bàn phím — cũng là đường trợ năng thật:
 * focus trigger, ArrowDown để mở, gõ chữ đầu của nhãn (typeahead) để nhảy tới
 * option, Enter để chọn. Tránh `findByRole` chờ Presence của Motion trong jsdom
 * khiến test treo tới hết timeout khi cleanup.
 */
export async function chooseArcSelectOption(
  trigger: HTMLElement,
  optionName: string
): Promise<void> {
  trigger.focus();
  fireEvent.keyDown(trigger, { key: 'ArrowDown' });
  // fireEvent flushes the open synchronously. Avoid findBy*: its async timer
  // drain can be starved by Floating UI/Motion work in jsdom. Scope the exact
  // text to the open listbox, without computing every option's accessible name.
  const listbox = screen.getByRole('listbox', { hidden: true });
  const label = within(listbox).getByText(optionName, { exact: true });
  const option = label.closest<HTMLElement>('[role="option"]');
  if (!option) throw new Error(`No select option for ${optionName}`);
  option.focus();
  fireEvent.keyDown(option, { key: 'Enter' });
}
