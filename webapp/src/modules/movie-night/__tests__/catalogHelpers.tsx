import { vi } from 'vitest';
import type { CollectionItemDto, SearchItemDto, TitleDto } from '../api';

export const search = (over: Partial<SearchItemDto> = {}): SearchItemDto => ({
  source: 'tmdb',
  kind: 'movie',
  externalId: '603',
  title: 'Матрица',
  originalTitle: 'The Matrix',
  year: 1999,
  posterFile: 'abc123.jpg',
  inCollection: false,
  ...over,
});

export const title = (over: Partial<TitleDto> = {}): TitleDto => ({
  id: 't1',
  kind: 'movie',
  title: 'Матрица',
  originalTitle: 'The Matrix',
  year: 1999,
  genres: ['Боевик', 'Фантастика'],
  runtimeMinutes: 136,
  episodeRuntimeMinutes: null,
  seasonCount: null,
  overview: 'Программист Нео узнаёт правду о мире.',
  posterFile: 'abc123.jpg',
  inCollection: false,
  addedAt: null,
  ...over,
});

export const entry = (over: Partial<CollectionItemDto> = {}): CollectionItemDto => ({
  titleId: 't1',
  kind: 'movie',
  title: 'Матрица',
  year: 1999,
  posterFile: 'abc123.jpg',
  addedAt: '2026-01-15T20:30:00Z',
  ...over,
});

/** 2026-01-15T20:30Z в тестовом поясе Asia/Vladivostok (UTC+10) — уже 16.01.2026: ловит getUTC*-форматирование. */
export const ADDED_AT = '2026-01-15T20:30:00Z';
export const ADDED_AT_LOCAL = '16.01.2026';

export const imageResponse = (): Response => new Response(new Uint8Array([1, 2, 3]), { status: 200, headers: { 'Content-Type': 'image/png' } });

/** jsdom не реализует URL.createObjectURL/revokeObjectURL: заглушки с журналом. Вернуть всё назад — restoreObjectUrls(). */
export function stubObjectUrls() {
  const created: string[] = [];
  const revoked: string[] = [];
  const original = { create: URL.createObjectURL, revoke: URL.revokeObjectURL };
  Object.defineProperty(URL, 'createObjectURL', {
    configurable: true,
    writable: true,
    value: vi.fn(() => {
      const url = `blob:poster-${created.length + 1}`;
      created.push(url);
      return url;
    }),
  });
  Object.defineProperty(URL, 'revokeObjectURL', {
    configurable: true,
    writable: true,
    value: vi.fn((url: string) => {
      revoked.push(url);
    }),
  });
  return {
    created,
    revoked,
    restore() {
      Object.defineProperty(URL, 'createObjectURL', { configurable: true, writable: true, value: original.create });
      Object.defineProperty(URL, 'revokeObjectURL', { configurable: true, writable: true, value: original.revoke });
    },
  };
}

export const posterPath = (size: 'w154' | 'w342', file: string): string => `/movienight/posters/${size}/${file}`;
