import { describe, expect, it } from 'vitest';
import { localMinute, resolveEndMinute } from '../time';

const utc = Date.parse;

describe('manual completion time in the saved workout time zone', () => {
  it('uses the exact earliest moment when the last approach is within the edited minute', () => {
    const minimum = utc('2026-12-20T20:55:21.123Z');
    const proposed = utc('2026-12-20T21:15:33Z');

    expect(localMinute(proposed, 'Europe/Moscow')).toBe('2026-12-21T00:15');
    expect(resolveEndMinute('2026-12-20T23:55', 'Europe/Moscow', proposed, minimum, proposed)).toBe(minimum);
    expect(resolveEndMinute('2026-12-21T00:10', 'Europe/Moscow', proposed, minimum, proposed))
      .toBe(utc('2026-12-20T21:10:00Z'));
    expect(resolveEndMinute('2026-12-20T23:54', 'Europe/Moscow', proposed, minimum, proposed)).toBeNull();
    expect(resolveEndMinute('2026-12-21T00:16', 'Europe/Moscow', proposed, minimum, proposed)).toBeNull();
  });

  it('rejects a local time skipped when clocks advance', () => {
    const minimum = utc('2026-03-29T00:00:00Z');
    const now = utc('2026-03-29T03:00:00Z');

    expect(resolveEndMinute('2026-03-29T02:30', 'Europe/Berlin', now, minimum, now)).toBeNull();
  });

  it('prefers the proposed offset during a repeated hour and falls back to the remaining valid moment', () => {
    const early = utc('2026-10-25T00:30:00Z');
    const late = utc('2026-10-25T01:30:00Z');
    const now = utc('2026-10-25T03:00:00Z');
    const before = utc('2026-10-24T23:00:00Z');

    expect(resolveEndMinute('2026-10-25T02:30', 'Europe/Berlin', early, before, now)).toBe(early);
    expect(resolveEndMinute('2026-10-25T02:30', 'Europe/Berlin', late, before, now)).toBe(late);
    expect(resolveEndMinute('2026-10-25T02:30', 'Europe/Berlin', early, early + 60_000, now)).toBe(late);
  });
});
