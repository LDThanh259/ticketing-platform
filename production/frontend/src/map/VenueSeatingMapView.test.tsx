import { createElement, forwardRef, type ReactNode } from 'react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { render } from '@testing-library/react';
import VenueSeatingMapView from './VenueSeatingMapView';
import type { VenueMapDto } from '../shared/mapApi';

beforeEach(() => {
  vi.stubGlobal('ResizeObserver', class {
    observe() {}
    unobserve() {}
    disconnect() {}
  });
});

vi.mock('react-konva', () => {
  const passthrough = (name: string, tag = 'div') => {
    const Component = forwardRef<HTMLDivElement, { children?: ReactNode; radius?: number; x?: number; y?: number }>(
      ({ children, radius, x, y, ...props }, ref) =>
        createElement(tag, { 'data-konva': name, 'data-radius': radius, 'data-x': x, 'data-y': y, ref, ...props }, children),
    );
    Component.displayName = `Konva${name}`;
    return Component;
  };
  return {
    Stage: passthrough('Stage'),
    Layer: passthrough('Layer'),
    Line: passthrough('Line'),
    Circle: passthrough('Circle', 'span'),
    Image: passthrough('Image', 'img'),
    Text: passthrough('Text', 'span'),
  };
});

describe('VenueSeatingMapView', () => {
  it('computes seat radius from actual seat coordinates instead of synthetic horizontal polygon grid', () => {
    // 20 ghế đặt dọc trong vùng hẹp rộng 100, cao 1000
    // Toạ độ thực: x = 50, y = 25, 75, 125, ... 975 (khoảng cách thực là 50)
    // Nếu dùng lưới sinh từ polygon (giả định ghế xếp ngang), khoảng cách giả là ~4.4, bán kính bị giảm xuống 1.86.
    // Với toạ độ thực, khoảng cách là 50 => bán kính không bị ép giảm mà giữ ở preferred radius.
    const verticalSeats = Array.from({ length: 20 }, (_, i) => ({
      id: `seat-${i + 1}`,
      seatNumber: String(i + 1),
      positionX: 50,
      positionY: 25 + i * 50,
      isActive: true,
    }));

    const mockMap: VenueMapDto = {
      venueId: 'venue-1',
      version: 1,
      sections: [
        {
          id: 'sec-vertical',
          name: 'Khu Dọc',
          type: 1,
          color: '#3b82f6',
          points: [0, 0, 100, 0, 100, 1000, 0, 1000],
          seatCount: 20,
          rows: [
            {
              id: 'row-1',
              rowLabel: 'A',
              displayOrder: 0,
              seatCount: 20,
              isGenerated: false,
              seats: verticalSeats,
            },
          ],
        },
      ],
    };

    const { container } = render(
      <VenueSeatingMapView
        map={mockMap}
        variant="booking"
      />,
    );

    // Tìm các Circle ghế được render
    const circles = container.querySelectorAll('span[data-konva="Circle"]');
    expect(circles.length).toBe(20);

    // Bán kính của ghế phải >= 7 (không bị giảm xuống ~1.86 như khi tính theo lưới ngang giả)
    const firstCircle = circles[0];
    const radiusAttr = Number(firstCircle.getAttribute('data-radius'));
    expect(radiusAttr).toBeGreaterThanOrEqual(7);

    // Toạ độ thực tế phải được giữ nguyên (x = 50, y = 25)
    expect(Number(firstCircle.getAttribute('data-x'))).toBe(50);
    expect(Number(firstCircle.getAttribute('data-y'))).toBe(25);
  });
});
