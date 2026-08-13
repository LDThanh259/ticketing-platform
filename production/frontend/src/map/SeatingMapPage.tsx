import { useMemo, useState } from 'react';
import { Circle, Layer, Stage, Text } from 'react-konva';
import { generateSeats, Seat } from './seats';

const colors = {
  available: '#2563eb',
  selected: '#16a34a',
  held: '#d97706',
  sold: '#64748b',
};

export default function SeatingMapPage() {
  const [seatCount, setSeatCount] = useState(1000);
  const [selectedId, setSelectedId] = useState<string | null>(null);
  const seats = useMemo(() => generateSeats(seatCount), [seatCount]);
  const selectedSeat = seats.find((seat) => seat.id === selectedId);

  function selectSeat(seat: Seat) {
    if (seat.status === 'available') {
      setSelectedId(seat.id);
    }
  }

  return (
    <main className="map-page">
      <aside className="map-sidebar">
        <h1>So do ghe</h1>
        <label>
          Benchmark dataset
          <select value={seatCount} onChange={(event) => setSeatCount(Number(event.target.value))}>
            <option value={1000}>1.000 seats</option>
            <option value={10000}>10.000 seats</option>
            <option value={50000}>50.000 seats</option>
          </select>
        </label>
        <p>Selected: {selectedSeat?.label ?? 'None'}</p>
        <AccessibleSeatList seats={seats.slice(0, 200)} selectedId={selectedId} onSelect={selectSeat} />
      </aside>
      <section className="map-canvas" aria-label="Seat map canvas">
        <Stage width={960} height={640} draggable>
          <Layer listening={false}>
            <Text x={400} y={24} text="STAGE" fontSize={16} fill="#334155" />
          </Layer>
          <Layer>
            {seats.map((seat) => (
              <Circle
                key={seat.id}
                x={seat.x}
                y={seat.y}
                radius={selectedId === seat.id ? 7 : 5}
                fill={selectedId === seat.id ? colors.selected : colors[seat.status]}
                onClick={() => selectSeat(seat)}
                onTap={() => selectSeat(seat)}
              />
            ))}
          </Layer>
        </Stage>
      </section>
    </main>
  );
}

function AccessibleSeatList({
  seats,
  selectedId,
  onSelect,
}: {
  seats: Seat[];
  selectedId: string | null;
  onSelect: (seat: Seat) => void;
}) {
  return (
    <div className="seat-list" role="listbox" aria-label="Accessible seat list">
      {seats.map((seat) => (
        <button
          key={seat.id}
          type="button"
          disabled={seat.status !== 'available'}
          aria-selected={selectedId === seat.id}
          onClick={() => onSelect(seat)}
        >
          {seat.label} - {seat.status} - {seat.price.toLocaleString('vi-VN')} VND
        </button>
      ))}
    </div>
  );
}
