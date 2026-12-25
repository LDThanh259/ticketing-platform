import { describe, expect, it } from 'vitest';
import { computeSeatRadius, editorZoneToRequest, generateSeatPositions, sectionToEditorZone } from './mapModel';
import type { MapSectionDto } from '../shared/mapApi';

describe('generated seat layout', () => {
  it('keeps a generated grid canonical through load, preview, and save', () => {
    const section: MapSectionDto = {
      id: 'section-1', name: 'A', type: 1, points: [0, 0, 100, 0, 100, 100, 0, 100],
      seatCount: 2, rows: [{
        id: 'row-1', rowLabel: 'A', displayOrder: 0, seatCount: 2, isGenerated: true,
        seats: [
          { id: 'seat-1', seatNumber: '1', positionX: null, positionY: null, isActive: true },
          { id: 'seat-2', seatNumber: '2', positionX: null, positionY: null, isActive: true },
        ],
      }],
    };

    const zone = sectionToEditorZone(section);
    expect(zone.rows[0]?.seats).toBeUndefined();
    expect(editorZoneToRequest(zone).rows?.[0]?.seats).toBeUndefined();

    const positions = generateSeatPositions(section.points ?? [], [{ label: 'A', seatCount: 2 }]);
    expect(positions[0]?.seats).toHaveLength(2);
    expect(positions[0]?.seats.every((seat) => Number.isFinite(seat.x) && Number.isFinite(seat.y))).toBe(true);
  });

  it('caps seat radius on dense layouts to avoid overlapping', () => {
    // 100 seats in a row of width 1000 => spacing ~8.5
    const denseSeats = Array.from({ length: 100 }, (_, i) => ({
      x: 80 + i * 8.48,
      y: 50,
      positioned: true,
    }));

    // With fitScale = 0.5, uncapped 7 / 0.5 = 14 would overlap heavily.
    // computeSeatRadius should cap to minPitch * 0.42 ≈ 8.48 * 0.42 ≈ 3.56
    const radius = computeSeatRadius([{ seats: denseSeats }], 0.5);
    expect(radius).toBeLessThan(4.0);
    expect(radius).toBeGreaterThan(3.0);
    // Diameter is strictly less than distance between centers
    expect(radius * 2).toBeLessThan(8.48);
  });

  it('preserves full preferred radius on sparse layouts', () => {
    const sparseSeats = [
      { x: 100, y: 50, positioned: true },
      { x: 300, y: 50, positioned: true },
    ];
    // Spacing 200 => pitch allows up to 200 * 0.42 = 84, so preferred 7 / 0.5 = 14 is preserved
    const radius = computeSeatRadius([{ seats: sparseSeats }], 0.5);
    expect(radius).toBe(14);
  });

  it('calculates row distance across both axes and remains invariant under 90-degree rotation', () => {
    // 2 hàng, mỗi hàng 1 ghế cách nhau 8 đơn vị
    // Trước xoay (khoảng cách dọc theo trục Y)
    const beforeRotation = [
      { seats: [{ x: 100, y: 100, positioned: true }] },
      { seats: [{ x: 100, y: 108, positioned: true }] },
    ];
    // Sau xoay 90° (khoảng cách ngang theo trục X)
    const afterRotation = [
      { seats: [{ x: 100, y: 100, positioned: true }] },
      { seats: [{ x: 108, y: 100, positioned: true }] },
    ];

    // Tại fitScale = 0.5, bán kính ưa thích là 7 / 0.5 = 14.
    // Khoảng cách là 8 => bán kính phải được giới hạn bằng 8 * 0.42 = 3.36 trên cả hai trục
    const radiusBefore = computeSeatRadius(beforeRotation, 0.5);
    const radiusAfter = computeSeatRadius(afterRotation, 0.5);

    expect(radiusBefore).toBeCloseTo(3.36, 2);
    expect(radiusAfter).toBeCloseTo(3.36, 2);
    expect(radiusAfter).toBe(radiusBefore);
  });

  it('correctly uses actual coordinates for vertically arranged rows without artificially shrinking radius', () => {
    // 20 ghế đặt dọc trong vùng rộng 100, cao 1000 với khoảng cách thực là 50
    const verticalSeats = Array.from({ length: 20 }, (_, i) => ({
      x: 50,
      y: 25 + i * 50,
      positioned: true,
    }));

    // Khoảng cách thực là 50 => maxRadius = 50 * 0.42 = 21 >= 14 (preferred tại fitScale = 0.5)
    // Bán kính không bị giảm xuống ~1.86 như khi dùng lưới giả của polygon 100x1000
    const radius = computeSeatRadius([{ seats: verticalSeats }], 0.5);
    expect(radius).toBe(14);
  });

  it('limits radius by seat-to-seat distance, not row centroids (step 2a and 2b)', () => {
    // Tái hiện: Hàng A gồm (50,100), (150,100) có tâm (100, 100)
    //          Hàng B gồm (0,101), (200,101) có tâm (100, 101)
    // Khoảng cách tâm = 1, nhưng khoảng cách giữa các ghế gần nhất là ~50.
    // Tại fitScale = 0.5, bán kính phải là 14 thay vì bị ép xuống 1.5.
    const consecutiveRows = [
      { seats: [{ x: 50, y: 100, positioned: true }, { x: 150, y: 100, positioned: true }] },
      { seats: [{ x: 0, y: 101, positioned: true }, { x: 200, y: 101, positioned: true }] },
    ];
    expect(computeSeatRadius(consecutiveRows, 0.5)).toBe(14);

    // Bước 2b: Hàng không liên tiếp trong danh sách nhưng có tâm gần nhau
    const nonConsecutiveRows = [
      { seats: [{ x: 50, y: 100, positioned: true }, { x: 150, y: 100, positioned: true }] },
      { seats: [{ x: 50, y: 400, positioned: true }, { x: 150, y: 400, positioned: true }] },
      { seats: [{ x: 0, y: 101, positioned: true }, { x: 200, y: 101, positioned: true }] },
    ];
    expect(computeSeatRadius(nonConsecutiveRows, 0.5)).toBe(14);
  });

  it('handles large layouts (200 rows x 200 seats) efficiently with spatial pruning and caching', () => {
    // 200 hàng x 200 ghế = 40.000 ghế
    const largeLayout = Array.from({ length: 200 }, (_, r) => ({
      seats: Array.from({ length: 200 }, (_, c) => ({
        x: c * 10,
        y: r * 8,
        positioned: true,
      })),
    }));

    // Ngân sách wall-clock cố tình nới: CI chạy song song nhiều worker nên cùng một
    // layout có thể mất nhiều lần thời gian so với máy dev (đã quan sát 562ms so với
    // 250ms). Ngưỡng 2000ms vẫn bắt đúng hồi quy mà test này canh: đường không prune
    // mất ~3 giây. Các lời gọi sau được chặn bằng so sánh tương đối với lần đầu.
    const uncachedBudgetMs = 2000;

    const start1 = performance.now();
    const radius1 = computeSeatRadius(largeLayout, 0.5);
    const duration1 = performance.now() - start1;

    // Khoảng cách hàng là 8 => maxRadius = 8 * 0.42 = 3.36
    expect(radius1).toBeCloseTo(3.36, 2);
    // Lần đầu phải nhanh hơn hẳn đường "đơ 3 giây" trước khi có spatial pruning.
    expect(duration1).toBeLessThan(uncachedBudgetMs);

    // Lần gọi lặp lại trên cùng reference + cùng scale chỉ là tra WeakMap (O(1)): phải rẻ
    // hơn hẳn lần đầu. So sánh tương đối để không phụ thuộc tốc độ máy.
    const cachedBudgetMs = Math.max(10, duration1 / 2);

    // Lần gọi thứ 2 trên cùng reference: hoàn thành tức thì nhờ WeakMap
    const start2 = performance.now();
    const radius2 = computeSeatRadius(largeLayout, 0.5);
    const duration2 = performance.now() - start2;
    expect(radius2).toBe(radius1);
    expect(duration2).toBeLessThan(cachedBudgetMs);

    // Khi zoom (fitScale thay đổi): tái sử dụng minPitch từ cache hình học
    const start3 = performance.now();
    const radius3 = computeSeatRadius(largeLayout, 1.0);
    const duration3 = performance.now() - start3;
    expect(radius3).toBeCloseTo(3.36, 2);
    // Đổi scale (lần 3) hay clone layout (lần 4) vẫn phải quét tuyến tính 40.000 ghế để dựng
    // toạ độ và đối chiếu geometry; sau khi JIT ấm, đường này chỉ nhanh hơn đường không cache
    // ~1,5 lần (đo được ~2ms so với ~3ms), còn duration1 phần lớn là thời gian khởi động JIT.
    // Vì vậy KHÔNG so với duration1/2 (từng làm CI đỏ ngẫu nhiên: 21,8ms so với 13,7ms) —
    // chỉ chặn hồi quy về đường không prune ~3 giây như lần đầu.
    expect(duration3).toBeLessThan(uncachedBudgetMs);

    // Array reference mới nhưng cùng geometry (như render lại của VenueSeatingMapView):
    // nhận diện qua fingerprint cache
    const clonedLayout = largeLayout.map((r) => ({ seats: r.seats.map((s) => ({ ...s })) }));
    const start4 = performance.now();
    const radius4 = computeSeatRadius(clonedLayout, 0.5);
    const duration4 = performance.now() - start4;
    expect(radius4).toBe(radius1);
    expect(duration4).toBeLessThan(uncachedBudgetMs);
  });

  it('verifies full geometry when hash matches, preventing collision corruption', () => {
    // Layout 1: 4 ghế tại (0,0), (40,40), (49,9), (100,100)
    // Khoảng cách nhỏ nhất giữa (40,40) và (49,9) là sqrt(9^2 + (-31)^2) = sqrt(81 + 961) = sqrt(1042) ≈ 32.28
    // Tại fitScale = 0.5, preferredRadius = 7 / 0.5 = 14 => minPitch * 0.42 ≈ 13.56
    const layout1 = [
      { seats: [{ x: 0, y: 0, positioned: true }, { x: 40, y: 40, positioned: true }] },
      { seats: [{ x: 49, y: 9, positioned: true }, { x: 100, y: 100, positioned: true }] },
    ];

    // Layout 2: đổi ghế (49,9) thành (48,40)
    // Chú ý: 31 * 49 + 9 = 1528 và 31 * 48 + 40 = 1528 (dễ trùng hash tuyến tính 31*x + y)
    // Khoảng cách giữa (40,40) và (48,40) là 8 => bán kính đúng phải là 8 * 0.42 = 3.36
    const layout2 = [
      { seats: [{ x: 0, y: 0, positioned: true }, { x: 40, y: 40, positioned: true }] },
      { seats: [{ x: 48, y: 40, positioned: true }, { x: 100, y: 100, positioned: true }] },
    ];

    const r1 = computeSeatRadius(layout1, 0.5);
    expect(r1).toBeCloseTo(13.56, 2);

    const r2 = computeSeatRadius(layout2, 0.5);
    expect(r2).toBeCloseTo(3.36, 2);

    // Gọi lại layout 1 để xác nhận cache của layout 1 không bị đè hỏng
    const r1Again = computeSeatRadius(layout1, 0.5);
    expect(r1Again).toBeCloseTo(13.56, 2);
  });
});
