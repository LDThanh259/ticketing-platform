export type SeatStatus = 'available' | 'selected' | 'held' | 'sold';

export interface Seat {
  id: string;
  label: string;
  x: number;
  y: number;
  price: number;
  status: SeatStatus;
}

export function generateSeats(count: number): Seat[] {
  const seats: Seat[] = [];
  const columns = 100;
  const spacing = 24;

  for (let i = 0; i < count; i++) {
    const row = Math.floor(i / columns);
    const col = i % columns;
    const rand = (i * 9301 + 49297) % 233280 / 233280;
    const status: SeatStatus = rand < 0.04 ? 'sold' : rand < 0.08 ? 'held' : 'available';

    seats.push({
      id: `seat-${i + 1}`,
      label: `${String.fromCharCode(65 + (row % 26))}${col + 1}`,
      x: 60 + col * spacing,
      y: 80 + row * spacing,
      price: row < 10 ? 1000000 : row < 30 ? 500000 : 200000,
      status,
    });
  }

  return seats;
}
