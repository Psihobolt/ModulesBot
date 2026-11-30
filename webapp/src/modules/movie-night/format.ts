import type { TitleKind } from './api';

export const kindLabel = (kind: TitleKind): string => (kind === 'movie' ? 'Фильм' : 'Сериал');

export const kindYear = (kind: TitleKind, year: number | null): string =>
  year === null ? kindLabel(kind) : `${kindLabel(kind)} · ${year}`;

export function formatRuntime(minutes: number): string {
  const h = Math.floor(minutes / 60);
  const m = minutes % 60;
  if (h === 0) return `${m} мин`;
  if (m === 0) return `${h} ч`;
  return `${h} ч ${m} мин`;
}

/** ДД.ММ.ГГГГ в локальном времени устройства. */
export function formatDate(iso: string): string {
  const d = new Date(iso);
  const p = (n: number): string => String(n).padStart(2, '0');
  return `${p(d.getDate())}.${p(d.getMonth() + 1)}.${d.getFullYear()}`;
}
