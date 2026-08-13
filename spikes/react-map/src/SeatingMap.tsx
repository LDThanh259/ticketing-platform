import React, { useState, useRef, useCallback, memo } from 'react';
import { Stage, Layer, Circle, Text, Group, Rect } from 'react-konva';
import Konva from 'konva';
import { generateSeats, SeatData, SeatStatus } from './seatsData';

const SEAT_RADIUS = 10;

const COLOR_MAP: Record<SeatStatus, string> = {
  available: '#3b82f6', // blue
  selected: '#22c55e',  // green
  held: '#f59e0b',      // amber/orange
  sold: '#64748b',      // slate gray
};

const SeatItem = memo(({ seat, onSelect }: { seat: SeatData; onSelect: (id: string) => void }) => {
  const isClickable = seat.status === 'available' || seat.status === 'selected';

  return (
    <Group
      x={seat.x}
      y={seat.y}
      onClick={() => isClickable && onSelect(seat.id)}
      onTap={() => isClickable && onSelect(seat.id)}
    >
      <Circle
        radius={SEAT_RADIUS}
        fill={COLOR_MAP[seat.status]}
        stroke="#1e293b"
        strokeWidth={1}
        shadowBlur={seat.status === 'selected' ? 8 : 0}
        shadowColor="#22c55e"
      />
    </Group>
  );
});

export const SeatingMap: React.FC = () => {
  const [seats, setSeats] = useState<SeatData[]>(() => generateSeats(2200));
  const [selectedSeatIds, setSelectedSeatIds] = useState<Set<string>>(new Set());
  const [scale, setScale] = useState(1);
  const stageRef = useRef<Konva.Stage | null>(null);

  const handleSelectSeat = useCallback((seatId: string) => {
    setSelectedSeatIds((prev) => {
      const next = new Set(prev);
      if (next.has(seatId)) {
        next.delete(seatId);
      } else {
        next.add(seatId);
      }
      return next;
    });

    setSeats((prevSeats) =>
      prevSeats.map((seat) => {
        if (seat.id !== seatId) return seat;
        const newStatus: SeatStatus = seat.status === 'selected' ? 'available' : 'selected';
        return { ...seat, status: newStatus };
      })
    );
  }, []);

  const handleWheel = (e: Konva.KonvaEventObject<WheelEvent>) => {
    e.evt.preventDefault();
    const stage = stageRef.current;
    if (!stage) return;

    const oldScale = stage.scaleX();
    const pointer = stage.getPointerPosition();
    if (!pointer) return;

    const scaleBy = 1.08;
    const newScale = e.evt.deltaY < 0 ? oldScale * scaleBy : oldScale / scaleBy;
    const clampedScale = Math.max(0.4, Math.min(newScale, 3.5));

    const mousePointTo = {
      x: (pointer.x - stage.x()) / oldScale,
      y: (pointer.y - stage.y()) / oldScale,
    };

    const newPos = {
      x: pointer.x - mousePointTo.x * clampedScale,
      y: pointer.y - mousePointTo.y * clampedScale,
    };

    stage.scale({ x: clampedScale, y: clampedScale });
    stage.position(newPos);
    setScale(clampedScale);
  };

  const selectedSeats = seats.filter((s) => selectedSeatIds.has(s.id));
  const totalPrice = selectedSeats.reduce((acc, s) => acc + s.price, 0);

  return (
    <div style={{ display: 'flex', height: '100vh', backgroundColor: '#0f172a', color: '#f8fafc' }}>
      {/* Sidebar */}
      <div style={{ width: '320px', padding: '24px', backgroundColor: '#1e293b', borderRight: '1px solid #334155', display: 'flex', flexDirection: 'column', gap: '20px' }}>
        <h2>Konva.js Seating Map</h2>
        <div style={{ fontSize: '14px', color: '#94a3b8' }}>
          <div>Total rendered seats: <strong>{seats.length}</strong></div>
          <div>Current Zoom: <strong>{(scale * 100).toFixed(0)}%</strong></div>
        </div>

        <div style={{ display: 'flex', flexDirection: 'column', gap: '8px' }}>
          <h4>Legend</h4>
          <div style={{ display: 'flex', alignItems: 'center', gap: '10px' }}>
            <div style={{ width: 16, height: 16, borderRadius: '50%', backgroundColor: COLOR_MAP.available }} /> Available
          </div>
          <div style={{ display: 'flex', alignItems: 'center', gap: '10px' }}>
            <div style={{ width: 16, height: 16, borderRadius: '50%', backgroundColor: COLOR_MAP.selected }} /> Selected
          </div>
          <div style={{ display: 'flex', alignItems: 'center', gap: '10px' }}>
            <div style={{ width: 16, height: 16, borderRadius: '50%', backgroundColor: COLOR_MAP.held }} /> Held (Other buyers)
          </div>
          <div style={{ display: 'flex', alignItems: 'center', gap: '10px' }}>
            <div style={{ width: 16, height: 16, borderRadius: '50%', backgroundColor: COLOR_MAP.sold }} /> Sold
          </div>
        </div>

        <div style={{ marginTop: 'auto', backgroundColor: '#0f172a', padding: '16px', borderRadius: '8px' }}>
          <h4>Selection Summary</h4>
          <p>Selected Seats: <strong>{selectedSeatIds.size}</strong></p>
          <p>Total Price: <strong>{totalPrice.toLocaleString('vi-VN')} VND</strong></p>
        </div>
      </div>

      {/* Canvas */}
      <div style={{ flex: 1, position: 'relative' }}>
        <Stage
          width={window.innerWidth - 320}
          height={window.innerHeight}
          draggable
          onWheel={handleWheel}
          ref={stageRef}
        >
          <Layer>
            {/* Stage Header Indicator */}
            <Rect x={400} y={40} width={800} height={30} fill="#334155" cornerRadius={6} />
            <Text x={760} y={48} text="STAGE" fontSize={16} fill="#94a3b8" fontStyle="bold" />

            {/* Seats */}
            {seats.map((seat) => (
              <SeatItem key={seat.id} seat={seat} onSelect={handleSelectSeat} />
            ))}
          </Layer>
        </Stage>
      </div>
    </div>
  );
};
