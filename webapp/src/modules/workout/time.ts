import type { Session } from './api';
import { sessionSets } from './format';

const minuteMs = 60_000;
const hourMs = 60 * minuteMs;

export function currentTimeZone(): string {
  try {
    return Intl.DateTimeFormat().resolvedOptions().timeZone || 'UTC';
  } catch {
    return 'UTC';
  }
}

function timeFormatter(timeZone: string): Intl.DateTimeFormat {
  return new Intl.DateTimeFormat('sv-SE', {
    timeZone, year: 'numeric', month: '2-digit', day: '2-digit', hour: '2-digit', minute: '2-digit',
    hourCycle: 'h23',
  });
}

function formatMinute(time: number, formatter: Intl.DateTimeFormat): string {
  const parts = Object.fromEntries(formatter.formatToParts(time).map(({ type, value }) => [type, value]));
  return `${parts.year}-${parts.month}-${parts.day}T${parts.hour}:${parts.minute}`;
}

export function localMinute(time: number, timeZone: string): string {
  return formatMinute(time, timeFormatter(timeZone));
}

function lowerBoundInMilliseconds(iso: string): number {
  const submillisecond = /\.\d{3}([0-9]+)/.exec(iso)?.[1];
  return Date.parse(iso) + (submillisecond && /[1-9]/.test(submillisecond) ? 1 : 0);
}

export function earliestEnd(session: Session): number {
  return sessionSets(session).reduce((latest, set) =>
    Math.max(latest, lowerBoundInMilliseconds(set.performedAt)), lowerBoundInMilliseconds(session.startedAt));
}

function offsetAt(time: number, formatter: Intl.DateTimeFormat): number {
  return Date.parse(`${formatMinute(time, formatter)}Z`) - Math.floor(time / minuteMs) * minuteMs;
}

/** Преобразует ручную минуту в момент в часовом поясе занятия, включая переходы часов. */
export function resolveEndMinute(
  text: string, timeZone: string, proposed: number, minimum: number, now: number,
): number | null {
  const localAsUtc = Date.parse(`${text}Z`);
  if (!Number.isFinite(localAsUtc)) return null;

  const formatter = timeFormatter(timeZone);
  const offsets = new Set<number>();
  // Смещения по обе стороны перехода и на дату начала. Это также учитывает зоны с неполным часом.
  for (const hours of [-36, -12, 0, 12, 36]) offsets.add(offsetAt(localAsUtc + hours * hourMs, formatter));
  const preferredOffset = offsetAt(proposed, formatter);
  offsets.add(preferredOffset);

  const candidates = [...offsets]
    .map((offset) => {
      const firstInMinute = localAsUtc - offset;
      return { offset, firstInMinute, allowed: Math.max(firstInMinute, minimum) };
    })
    .filter(({ firstInMinute, allowed }) =>
      allowed < firstInMinute + minuteMs &&
      allowed <= now &&
      formatMinute(allowed, formatter) === text,
    )
    .sort((a, b) => a.allowed - b.allowed);
  return candidates.find(({ offset }) => offset === preferredOffset)?.allowed ?? candidates[0]?.allowed ?? null;
}
