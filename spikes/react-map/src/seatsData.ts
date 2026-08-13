export type SeatStatus = 'available' | 'selected' | 'held' | 'sold';
export type SeatCategory = 'VIP' | 'Standard' | 'Economy';

export interface SeatData {
  id: string;
  label: string;
  section: string;
  x: number;
  y: number;
  category: SeatCategory;
  price: number;
  status: SeatStatus;
}

export function generateSeats(count: number = 2200): SeatData[] {
  const seats: SeatData[] = [];
  const cols = 50;
  const spacing = 28;
  const offsetX = 80;
  const offsetY = 120;

  for (let i = 0; i < count; i++) {
    const row = Math.floor(i / cols);
    const col = i % cols;
    const rowLabel = String.fromCharCode(65 + Math.floor(row / 26)) + String.fromCharCode(65 + (row % 26));

    let category: SeatCategory = 'Economy';
    let price = 200000;
    if (row < 5) {
      category = 'VIP';
      price = 1000000;
    } else if (row < 20) {
      category = 'Standard';
      price = 500000;
    }

    // Random initial status for demonstration
    let status: SeatStatus = 'available';
    const rand = Math.random();
    if (rand < 0.05) status = 'sold';
    else if (rand < 0.1) status = 'held';

    seats.push({
      id: `seat-${i + 1}`,
      label: `${rowLabel}${col + 1}`,
      section: row < 15 ? 'Stage Front' : 'Main Hall',
      x: offsetX + col * spacing + (col > 24 ? 40 : 0), // Aisle in the middle
      y: offsetY + row * spacing + (row > 10 ? 30 : 0),
      category,
      price,
      status,
    });
  }

  return seats;
}
