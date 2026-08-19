import { useState } from 'react';
import { Card } from '../card/Card';

export interface MiniCalendarProps {
  selectRange?: boolean;
  value?: Date;
  onChange?: (date: Date) => void;
}

const WEEKDAYS = ['Mo', 'Tu', 'We', 'Th', 'Fr', 'Sa', 'Su'];

function startOfDay(date: Date): Date {
  return new Date(date.getFullYear(), date.getMonth(), date.getDate());
}

export function MiniCalendar({ selectRange = false, value, onChange }: MiniCalendarProps) {
  const [internal, setInternal] = useState<Date>(() => startOfDay(value ?? new Date()));
  const [rangeStart, setRangeStart] = useState<Date | null>(null);
  const viewDate = value ? startOfDay(value) : internal;

  const year = viewDate.getFullYear();
  const month = viewDate.getMonth();
  const firstWeekday = (new Date(year, month, 1).getDay() + 6) % 7;
  const daysInMonth = new Date(year, month + 1, 0).getDate();

  const cells: (Date | null)[] = [
    ...Array.from({ length: firstWeekday }, () => null),
    ...Array.from({ length: daysInMonth }, (_, index) => new Date(year, month, index + 1)),
  ];

  function handleSelect(date: Date) {
    if (selectRange && rangeStart) {
      onChange?.(date);
      setRangeStart(null);
      setInternal(date);
      return;
    }
    if (selectRange) {
      setRangeStart(date);
      setInternal(date);
      return;
    }
    onChange?.(date);
    setInternal(date);
  }

  const today = startOfDay(new Date());
  const isToday = (date: Date) => date.getTime() === today.getTime();
  const isInRange = (date: Date) => rangeStart != null && date.getTime() >= rangeStart.getTime();

  function moveMonth(delta: number) {
    setInternal(new Date(year, month + delta, 1));
  }

  return (
    <Card className="ui-calendar-card">
      <div className="ui-calendar-header">
        <button type="button" onClick={() => moveMonth(-1)} aria-label="Previous month">
          ‹
        </button>
        <strong>{viewDate.toLocaleDateString('en-US', { month: 'long', year: 'numeric' })}</strong>
        <button type="button" onClick={() => moveMonth(1)} aria-label="Next month">
          ›
        </button>
      </div>
      <div className="ui-calendar-weekdays">
        {WEEKDAYS.map((day) => (
          <span key={day}>{day}</span>
        ))}
      </div>
      <div className="ui-calendar-grid">
        {cells.map((date, index) =>
          date == null ? (
            <span key={`empty-${index}`} />
          ) : (
            <button
              type="button"
              key={date.toISOString()}
              className={[
                'ui-calendar-day',
                isToday(date) ? 'ui-calendar-today' : '',
                isInRange(date) ? 'ui-calendar-range' : '',
              ]
                .filter(Boolean)
                .join(' ')}
              onClick={() => handleSelect(date)}
            >
              {date.getDate()}
            </button>
          )
        )}
      </div>
    </Card>
  );
}
