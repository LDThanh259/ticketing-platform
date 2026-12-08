import type { MapSectionDto } from '../shared/mapApi';

export function hasSectionPolygon(section: MapSectionDto): boolean {
  const points = section.points;
  return !!points && points.length >= 6 && points.length % 2 === 0 && points.every(Number.isFinite);
}

export function hasPositionedSeats(section: MapSectionDto): boolean {
  return section.rows.some((row) => row.seats?.some((seat) =>
    Number.isFinite(seat.positionX) && Number.isFinite(seat.positionY)));
}

/** Positions are already in the rotated image coordinate system. Never rotate them again. */
export function publicMapBounds(
  sections: MapSectionDto[],
  background?: { width: number; height: number },
): { x: number; y: number; width: number; height: number } {
  let minX = background ? 0 : Infinity;
  let minY = background ? 0 : Infinity;
  let maxX = background?.width ?? -Infinity;
  let maxY = background?.height ?? -Infinity;
  const include = (x: number, y: number) => {
    minX = Math.min(minX, x);
    minY = Math.min(minY, y);
    maxX = Math.max(maxX, x);
    maxY = Math.max(maxY, y);
  };
  for (const section of sections) {
    if (hasSectionPolygon(section)) {
      const points = section.points!;
      for (let index = 0; index < points.length; index += 2) include(points[index], points[index + 1]);
    }
    for (const row of section.rows) {
      for (const seat of row.seats ?? []) {
        if (Number.isFinite(seat.positionX) && Number.isFinite(seat.positionY)) include(seat.positionX!, seat.positionY!);
      }
    }
  }
  if (!Number.isFinite(minX)) return { x: 0, y: 0, width: 1200, height: 588 };
  const padding = 24;
  return { x: minX - padding, y: minY - padding,
    width: Math.max(1, maxX - minX) + padding * 2, height: Math.max(1, maxY - minY) + padding * 2 };
}
