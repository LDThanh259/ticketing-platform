import { describe, expect, it } from 'vitest';
import { displayText } from './displayText';

describe('admin displayText', () => {
  it('recovers legacy UTF-8 mojibake for display', () => {
    expect(displayText('KhÃ¡ch Demo')).toBe('Khách Demo');
    expect(displayText('Nguyá»…n')).toBe('Nguyễn');
  });

  it('preserves valid Vietnamese and text that cannot be losslessly decoded', () => {
    for (const name of ['Nguyễn Minh Ánh', 'Trần Bảo Ngọc', 'Ân', 'Khách Demo', 'Ãn', 'Admin']) {
      expect(displayText(name)).toBe(name);
    }
  });
});
