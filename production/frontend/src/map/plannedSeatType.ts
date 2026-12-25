import { isUnconfiguredMode, type TicketTypeDto } from '../shared/catalogApi';

export type PlannedSeatType = 'ga' | 'seat';
type Ticket = Pick<TicketTypeDto, 'id' | 'revision' | 'salesMode' | 'seatMapSectionId'>;

// Until a section is assigned the API stores both kinds as Unconfigured.
// Keep only a hint for this tab and ticket revision, never an allocation.
const key = (ticket: Ticket) => 'ticketing.planned-seating.' + ticket.id;

export function rememberSeatType(ticket: Ticket, kind?: PlannedSeatType) {
  try {
    if (kind && !ticket.seatMapSectionId && isUnconfiguredMode(ticket.salesMode)) {
      sessionStorage.setItem(key(ticket), `${ticket.revision ?? 0}:${kind}`);
    } else {
      sessionStorage.removeItem(key(ticket));
    }
  } catch {
    // Browser storage is optional. A successful ticket write must still succeed.
  }
}

export function plannedSeatType(ticket: Ticket): PlannedSeatType | undefined {
  if (ticket.seatMapSectionId || !isUnconfiguredMode(ticket.salesMode)) return;
  try {
    const hint = sessionStorage.getItem(key(ticket));
    if (hint === `${ticket.revision ?? 0}:ga`) return 'ga';
    if (hint === `${ticket.revision ?? 0}:seat`) return 'seat';
  } catch {
    return undefined;
  }
}
