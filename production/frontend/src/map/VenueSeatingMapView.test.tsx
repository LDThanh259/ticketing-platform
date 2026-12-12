import { createElement, forwardRef, type MouseEvent, type MouseEventHandler, type ReactNode } from 'react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, waitFor } from '@testing-library/react';
import VenueSeatingMapView from './VenueSeatingMapView';
import type { VenueMapDto } from '../shared/mapApi';

beforeEach(() => {
  vi.stubGlobal('ResizeObserver', class {
    observe() {}
    unobserve() {}
    disconnect() {}
  });
});

afterEach(() => {
  vi.unstubAllGlobals();
});

vi.mock('react-konva', () => {
  const passthrough = (name: string, tag = 'div') => {
    const Component = forwardRef<HTMLDivElement, { children?: ReactNode; radius?: number; x?: number; y?: number; onClick?: MouseEventHandler<HTMLDivElement> }>(
      ({ children, radius, x, y, onClick, ...props }, ref) =>
        createElement(tag, { 'data-konva': name, 'data-radius': radius, 'data-x': x, 'data-y': y, ref, ...props,
          onClick: onClick ? (event: MouseEvent<HTMLDivElement>) => { event.stopPropagation(); onClick(event); } : undefined }, children),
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
  const seatsOnlyMap: VenueMapDto = {
    venueId: 'imported-venue',
    sections: [{ id: 'section', name: 'Seated', type: 1, seatCount: 2, rows: [{
      id: 'row', rowLabel: 'R01', displayOrder: 0, seatCount: 2, seats: [
        { id: 'seat-a', seatNumber: 'R01-S001', isActive: true, positionX: 60, positionY: 120 },
        { id: 'seat-b', seatNumber: 'R01-S002', isActive: true, positionX: 2948, positionY: 14240 },
      ],
    }] }],
  };

  it('renders the public court background for a guest without an organization', async () => {
    localStorage.removeItem('ticketing.currentOrganizationId');
    const fetchMock = vi.fn().mockResolvedValue(
      new Response(new Blob(['court'], { type: 'image/png' }), { status: 200 }),
    );
    vi.stubGlobal('fetch', fetchMock);
    vi.stubGlobal('URL', class extends URL {
      static createObjectURL = vi.fn(() => 'blob:public-court');
      static revokeObjectURL = vi.fn();
    });
    const loadedUrls: string[] = [];
    vi.stubGlobal('Image', class {
      width = 1830;
      height = 1621;
      onload?: () => void;
      onerror?: () => void;
      set src(url: string) {
        loadedUrls.push(url);
        setTimeout(() => this.onload?.(), 0);
      }
    });

    const { container } = render(<VenueSeatingMapView map={{
      ...seatsOnlyMap,
      mapImageUrl: '/api/media/b6de036f-3ab9-4965-acdc-faed2436ab1a/download',
    }} variant="booking" />);

    await waitFor(() => expect(container.querySelector('[data-konva="Image"]')).toBeInTheDocument());
    expect(loadedUrls).toContain('blob:public-court');
    expect(new Headers(fetchMock.mock.calls[0]?.[1]?.headers).has('X-Organization-Id')).toBe(false);
    expect(container.querySelectorAll('[data-konva="Circle"]')).toHaveLength(2);
  });

  it.each(['default', 'booking'] as const)('renders positioned seats without a polygon in %s mode and fits the whole map', async (variant) => {
    const { container, getByRole } = render(<VenueSeatingMapView map={seatsOnlyMap} variant={variant} />);
    expect(container.querySelectorAll('[data-konva="Circle"]').length).toBeGreaterThanOrEqual(2);
    expect(container.querySelectorAll('[data-konva="Line"]')).toHaveLength(0);
    fireEvent.click(getByRole('button', { name: 'Vừa khung hình' }));
    await waitFor(() => {
      const stage = container.querySelector('[data-konva="Stage"]')!;
      const scale = Number(stage.getAttribute('scalex'));
      expect(scale).toBeLessThan(0.15);
      for (const circle of container.querySelectorAll('[data-konva="Circle"]')) {
        const x = Number(stage.getAttribute('data-x')) + Number(circle.getAttribute('data-x')) * scale;
        const y = Number(stage.getAttribute('data-y')) + Number(circle.getAttribute('data-y')) * scale;
        expect(x).toBeGreaterThanOrEqual(0);
        expect(x).toBeLessThanOrEqual(800);
        expect(y).toBeGreaterThanOrEqual(0);
        expect(y).toBeLessThanOrEqual(420);
      }
    });
  });

  it('keeps inventory seat selection and per-ticket order limits without polygon geometry', () => {
    const onSelectionChange = vi.fn();
    const props = {
      map: seatsOnlyMap, variant: 'booking' as const, onSelectionChange,
      ticketsBySection: { section: [{ id: 'ticket', name: 'VIP', status: 1, price: 10, maxPerOrder: 1 }] },
      availability: { showId: 'show', snapshotVersion: 1, serverTime: '2026-12-08T00:00:00Z', buckets: [], seats: [
        { id: 'unit-a', ticketTypeId: 'ticket', seatDefinitionId: 'seat-a', status: 0, version: 1, rowLabel: 'R01', seatNumber: 'R01-S001' },
        { id: 'unit-b', ticketTypeId: 'ticket', seatDefinitionId: 'seat-b', status: 0, version: 1, rowLabel: 'R01', seatNumber: 'R01-S002' },
      ] },
    };
    const { container, rerender } = render(<VenueSeatingMapView {...props} />);
    fireEvent.click(container.querySelectorAll('[data-konva="Circle"]')[0]);
    expect(onSelectionChange).toHaveBeenLastCalledWith(['unit-a']);
    onSelectionChange.mockClear();
    rerender(<VenueSeatingMapView {...props} selectedInventoryUnitIds={['unit-a']} />);
    fireEvent.click(container.querySelectorAll('[data-konva="Circle"]')[1]);
    expect(onSelectionChange).not.toHaveBeenCalled();
    fireEvent.click(container.querySelectorAll('[data-konva="Circle"]')[0]);
    expect(onSelectionChange).toHaveBeenLastCalledWith([]);
  });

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
