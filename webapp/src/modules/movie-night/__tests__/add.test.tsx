import { act, cleanup, fireEvent, screen, waitFor } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { tg } from '../../../platform/__tests__/fakeTelegram';
import { deferred, expectText, hasText, jsonResponse } from '../../../platform/__tests__/testUtils';
import { imageResponse, posterPath, search, stubObjectUrls } from './catalogHelpers';
import { mockApi, problem, renderAt } from './helpers';

vi.mock('../../../platform/telegram', async () => ({
  telegram: (await import('../../../platform/__tests__/fakeTelegram')).fakeTelegram,
}));

let urls: ReturnType<typeof stubObjectUrls>;
beforeEach(() => {
  tg.reset();
  urls = stubObjectUrls();
});
afterEach(() => {
  cleanup();
  vi.useRealTimers();
  urls.restore();
  vi.unstubAllGlobals();
});

const HINT = 'Введите название фильма или сериала либо вставьте ссылку TMDB или IMDb.';
const NOT_FOUND = 'Ничего не найдено. Попробуйте другое название.';
const FAILED = 'Не удалось выполнить поиск. Попробуйте ещё раз.';
const PLACEHOLDER = 'Название или ссылка TMDB / IMDb';
const ATTRIBUTION = 'Данные о фильмах — TMDB. This product uses the TMDB API but is not endorsed or certified by TMDB.';
const ADD = '/movienight/collection/add';

const searchKey = (q: string): string => `GET /movienight/catalog/search?query=${encodeURIComponent(q)}`;
const searchPath = (q: string): string => `/movienight/catalog/search?query=${encodeURIComponent(q)}`;
const input = (): HTMLInputElement => screen.getByPlaceholderText(PLACEHOLDER) as HTMLInputElement;
const type = (value: string): void => void fireEvent.change(input(), { target: { value } });
const enter = (): void => void fireEvent.submit(input().closest('form')!);
const searchCalls = (api: ReturnType<typeof mockApi>): string[] =>
  api.calls.filter((c) => c.path.startsWith('/movienight/catalog/search')).map((c) => c.path);

/** Продвигает фейковые таймеры и промисы внутри act (без ожиданий реального времени). */
const advance = (ms: number): Promise<void> => act(async () => void (await vi.advanceTimersByTimeAsync(ms)));

describe('«Добавить»: поле и подсказка (AC-22)', () => {
  it('AC22: empty field shows the hint, no request, MainButton hidden, attribution at the bottom', async () => {
    const api = mockApi({});
    renderAt(ADD);

    await expectText(HINT);
    expect(input().value).toBe('');
    expect(searchCalls(api)).toEqual([]);
    await waitFor(() => expect(tg.mainVisible).toBe(false));
    expect(hasText(ATTRIBUTION)).toBe(true);
  });

  it('AC22: input has placeholder, maxLength 200 and autofocus', async () => {
    mockApi({});
    renderAt(ADD);
    await expectText(HINT);

    expect(input().maxLength).toBe(200);
    await waitFor(() => expect(document.activeElement).toBe(input()));
  });

  it('AC22: attribution is visible in every state (results, empty, error)', async () => {
    mockApi({ [searchKey('а')]: jsonResponse({ items: [] }), [searchKey('б')]: problem(500, 'internal_error', 'x') });
    renderAt(ADD);
    expect(await screen.findByText(ATTRIBUTION)).toBeInTheDocument();

    type('а');
    enter();
    await expectText(NOT_FOUND);
    expect(hasText(ATTRIBUTION)).toBe(true);

    type('б');
    enter();
    await expectText(FAILED);
    expect(hasText(ATTRIBUTION)).toBe(true);
  });
});

describe('«Добавить»: запуск поиска (AC-22, fake timers)', () => {
  it('AC22: no request before 500 ms, exactly one request at 500 ms after the last change', async () => {
    vi.useFakeTimers();
    const api = mockApi({ [searchKey('матрица')]: jsonResponse({ items: [search()] }) });
    renderAt(ADD);
    await advance(0);

    type('матрица');
    await advance(499);
    expect(searchCalls(api)).toEqual([]);
    await advance(1);

    expect(searchCalls(api)).toEqual([searchPath('матрица')]);
    expect(hasText('Матрица')).toBe(true);
  });

  it('AC22: a burst of changes → a single request with the final value', async () => {
    vi.useFakeTimers();
    const api = mockApi({ [searchKey('матрица')]: jsonResponse({ items: [search()] }) });
    renderAt(ADD);
    await advance(0);

    for (const v of ['м', 'ма', 'мат', 'матр', 'матри', 'матриц', 'матрица']) {
      type(v);
      await advance(200);
    }
    expect(searchCalls(api)).toEqual([]); // 200 мс < 500 мс после каждого нажатия
    await advance(300);

    expect(searchCalls(api)).toEqual([searchPath('матрица')]);
  });

  it('AC22: Enter searches immediately and the pending debounce does not fire a second request', async () => {
    vi.useFakeTimers();
    const api = mockApi({ [searchKey('матрица')]: jsonResponse({ items: [search()] }) });
    renderAt(ADD);
    await advance(0);

    type('матрица');
    enter();
    await advance(0);
    expect(searchCalls(api)).toEqual([searchPath('матрица')]);
    await advance(1000);

    expect(searchCalls(api)).toEqual([searchPath('матрица')]);
  });

  it('AC22: whitespace-only value → hint, no request on timer or Enter', async () => {
    vi.useFakeTimers();
    const api = mockApi({});
    renderAt(ADD);
    await advance(0);

    type('   ');
    await advance(1000);
    enter();
    await advance(1000);

    expect(searchCalls(api)).toEqual([]);
    expect(hasText(HINT)).toBe(true);
    expect(hasText('Ищем…')).toBe(false);
  });

  it('AC22: the query is trimmed before the request', async () => {
    vi.useFakeTimers();
    const api = mockApi({ [searchKey('матрица')]: jsonResponse({ items: [] }) });
    renderAt(ADD);
    await advance(0);

    type('  матрица  ');
    await advance(500);

    expect(searchCalls(api)).toEqual([searchPath('матрица')]);
  });

  it('AC22: clearing the field cancels the pending request and shows the hint again', async () => {
    vi.useFakeTimers();
    const api = mockApi({ [searchKey('м')]: jsonResponse({ items: [search()] }) });
    renderAt(ADD);
    await advance(0);

    type('м');
    await advance(300);
    type('');
    await advance(1000);

    expect(searchCalls(api)).toEqual([]);
    expect(hasText(HINT)).toBe(true);
  });

  it('AC22: special characters are URL-encoded in the request', async () => {
    vi.useFakeTimers();
    const api = mockApi({ [searchKey('a&b=c d')]: jsonResponse({ items: [] }) });
    renderAt(ADD);
    await advance(0);

    type('a&b=c d');
    enter();
    await advance(0);

    expect(searchCalls(api)).toEqual(['/movienight/catalog/search?query=a%26b%3Dc%20d']);
  });
});

describe('«Добавить»: ?q= в URL (AC-22)', () => {
  it('AC22: the field value is stored in the URL via replace (no history growth)', async () => {
    mockApi({});
    const router = renderAt(ADD);
    await expectText(HINT);
    const before = router.state.historyAction;

    type('матрица');

    await waitFor(() => expect(router.state.location.search).toBe('?q=' + encodeURIComponent('матрица')));
    expect(router.state.historyAction).toBe('REPLACE');
    expect(before).not.toBe('REPLACE');
    type('');
    await waitFor(() => expect(router.state.location.search).toBe(''));
  });

  it('AC22: opening with ?q= fills the field and searches immediately (without waiting 500 ms)', async () => {
    const api = mockApi({ [searchKey('матрица')]: jsonResponse({ items: [search()] }) });
    renderAt(`${ADD}?q=${encodeURIComponent('матрица')}`);

    await expectText('Фильм · 1999');
    expect(input().value).toBe('матрица');
    expect(searchCalls(api)).toEqual([searchPath('матрица')]);
  });

  it('AC22: "Back" from a card restores the same results: result → card → back', async () => {
    const api = mockApi({
      [searchKey('матрица')]: jsonResponse({ items: [search()] }),
      'GET /movienight/catalog/tmdb/movie/603': () => new Promise<Response>(() => {}),
    });
    const router = renderAt(`${ADD}?q=${encodeURIComponent('матрица')}`);
    await expectText('Фильм · 1999');

    fireEvent.click(screen.getByText('Матрица'));
    await waitFor(() => expect(router.state.location.pathname).toBe('/movienight/catalog/tmdb/movie/603'));
    await act(async () => void (await router.navigate(-1)));

    await waitFor(() => expect(router.state.location.pathname).toBe(ADD));
    expect(input().value).toBe('матрица');
    await expectText('Фильм · 1999');
    expect(searchCalls(api).length).toBe(2);
  });

  it('AC22: ?q= consisting of spaces does not search', async () => {
    const api = mockApi({});
    renderAt(`${ADD}?q=%20%20`);

    await expectText(HINT);
    expect(searchCalls(api)).toEqual([]);
  });
});

describe('«Добавить»: состояния результата (AC-22)', () => {
  it('AC22: while the request is in flight shows "Ищем…", then the list replaces it', async () => {
    const pending = deferred<Response>();
    mockApi({ [searchKey('матрица')]: () => pending.promise });
    renderAt(ADD);

    type('матрица');
    enter();
    await expectText('Ищем…');
    expect(hasText(HINT)).toBe(false);
    pending.resolve(jsonResponse({ items: [search()] }));

    await expectText('Фильм · 1999');
    expect(hasText('Ищем…')).toBe(false);
  });

  it('AC22: results: title, "{Фильм|Сериал} · {год}", " · в коллекции" only for inCollection, year null → no year', async () => {
    mockApi({
      [searchKey('что-то')]: jsonResponse({
        items: [
          search(),
          search({ kind: 'series', externalId: '1396', title: 'Во все тяжкие', year: 2008, inCollection: true, posterFile: null }),
          search({ externalId: '5', title: 'Без года', year: null, posterFile: null }),
        ],
      }),
    });
    renderAt(ADD);

    type('что-то');
    enter();

    await expectText('Во все тяжкие');
    expect(hasText('Фильм · 1999')).toBe(true);
    expect(hasText('Сериал · 2008 · в коллекции')).toBe(true);
    expect(document.body.textContent?.match(/в коллекции/g)).toHaveLength(1);
    expect(hasText('Без года')).toBe(true);
    expect(hasText('Фильм · в коллекции')).toBe(false);
    expect(hasText('Фильм · null')).toBe(false);
    const text = document.body.textContent ?? '';
    expect(text.indexOf('Матрица')).toBeLessThan(text.indexOf('Во все тяжкие'));
    expect(text.indexOf('Во все тяжкие')).toBeLessThan(text.indexOf('Без года'));
  });

  it.each([
    ['movie', '603', '/movienight/catalog/tmdb/movie/603'],
    ['series', '1396', '/movienight/catalog/tmdb/series/1396'],
  ] as const)('AC22: pressing a %s result opens the TMDB card %s', async (kind, externalId, path) => {
    mockApi({
      [searchKey('x')]: jsonResponse({ items: [search({ kind, externalId, title: 'Результат' })] }),
      [`GET ${path}`]: () => new Promise<Response>(() => {}),
    });
    const router = renderAt(ADD);
    type('x');
    enter();
    await expectText('Результат');

    fireEvent.click(screen.getByText('Результат'));

    await waitFor(() => expect(router.state.location.pathname).toBe(path));
  });

  it('AC22: empty result shows "Ничего не найдено. Попробуйте другое название."', async () => {
    mockApi({ [searchKey('ничего')]: jsonResponse({ items: [] }) });
    renderAt(ADD);

    type('ничего');
    enter();

    await expectText(NOT_FOUND);
    expect(hasText('Ищем…')).toBe(false);
  });

  it.each([
    [400, 'movienight_link_unsupported', 'Поддерживаются ссылки TMDB и IMDb. Или введите название.'],
    [404, 'movienight_title_not_found', 'Фильм или сериал не найден.'],
    [502, 'movienight_provider_unavailable', 'TMDB сейчас недоступен. Попробуйте позже.'],
    [503, 'movienight_catalog_disabled', 'Поиск фильмов не настроен.'],
  ])('AC22: %i %s shows the response title', async (status, code, text) => {
    mockApi({ [searchKey('q')]: problem(status, code, text) });
    renderAt(ADD);

    type('q');
    enter();

    await expectText(text);
    expect(hasText(FAILED)).toBe(false);
  });

  it('AC22: validation_failed, 500 and unknown codes show the generic search error (not the server title)', async () => {
    mockApi({
      [searchKey('a')]: problem(400, 'validation_failed', 'Validation failed', { query: ['x'] }),
      [searchKey('b')]: problem(500, 'internal_error', 'Server blew up'),
      [searchKey('c')]: problem(418, 'weird', 'Чайник'),
    });
    renderAt(ADD);

    for (const q of ['a', 'b', 'c']) {
      type(q);
      enter();
      await waitFor(() => expect(hasText(FAILED)).toBe(true));
      expect(hasText('Validation failed')).toBe(false);
      expect(hasText('Server blew up')).toBe(false);
      expect(hasText('Чайник')).toBe(false);
      type('');
      await expectText(HINT);
    }
  });

  it('AC22: network error shows the generic search error', async () => {
    mockApi({
      [searchKey('q')]: () => {
        throw new TypeError('network down');
      },
    });
    renderAt(ADD);

    type('q');
    enter();

    await expectText(FAILED);
  });

  it('AC22: a failed search can be retried with Enter and then shows results', async () => {
    let attempt = 0;
    mockApi({
      [searchKey('q')]: () => {
        attempt += 1;
        return attempt === 1 ? problem(502, 'movienight_provider_unavailable', 'TMDB сейчас недоступен. Попробуйте позже.') : jsonResponse({ items: [search()] });
      },
    });
    renderAt(ADD);
    type('q');
    enter();
    await expectText('TMDB сейчас недоступен. Попробуйте позже.');

    enter();

    await expectText('Фильм · 1999');
    expect(hasText('TMDB сейчас недоступен')).toBe(false);
  });

  it('AC22: results show posters w154 through the API client', async () => {
    const api = mockApi({
      [searchKey('q')]: jsonResponse({ items: [search()] }),
      [`GET ${posterPath('w154', 'abc123.jpg')}`]: () => imageResponse(),
    });
    renderAt(ADD);

    type('q');
    enter();

    await waitFor(() => expect(document.querySelector('img')).not.toBeNull());
    expect(api.count('GET', posterPath('w154', 'abc123.jpg'))).toBe(1);
  });
});

describe('«Добавить»: устаревшие ответы (инвариант AC-22)', () => {
  it('AC22: the response to an older query arriving LATER is never shown', async () => {
    const first = deferred<Response>();
    mockApi({
      [searchKey('а')]: () => first.promise,
      [searchKey('аб')]: jsonResponse({ items: [search({ title: 'Новый результат', externalId: '2' })] }),
    });
    renderAt(ADD);

    type('а');
    enter();
    await expectText('Ищем…');
    type('аб');
    enter();
    await expectText('Новый результат');
    await act(async () => {
      first.resolve(jsonResponse({ items: [search({ title: 'Устаревший результат', externalId: '1' })] }));
      await first.promise;
    });

    expect(hasText('Новый результат')).toBe(true);
    expect(hasText('Устаревший результат')).toBe(false);
  });

  it('AC22: an older ERROR arriving later does not replace newer results', async () => {
    const first = deferred<Response>();
    mockApi({
      [searchKey('а')]: () => first.promise,
      [searchKey('аб')]: jsonResponse({ items: [search({ title: 'Новый результат' })] }),
    });
    renderAt(ADD);
    type('а');
    enter();
    await expectText('Ищем…');
    type('аб');
    enter();
    await expectText('Новый результат');

    await act(async () => {
      first.resolve(problem(502, 'movienight_provider_unavailable', 'TMDB сейчас недоступен. Попробуйте позже.'));
      await first.promise;
    });

    expect(hasText('Новый результат')).toBe(true);
    expect(hasText('TMDB сейчас недоступен')).toBe(false);
    expect(hasText(FAILED)).toBe(false);
  });

  it('AC22: after the field changed (no new search yet) the old result is not shown for the new value', async () => {
    const first = deferred<Response>();
    mockApi({ [searchKey('а')]: () => first.promise });
    renderAt(ADD);
    type('а');
    enter();
    await expectText('Ищем…');

    type('аб'); // новое значение поля, поиск по нему ещё не запущен (debounce)
    await act(async () => {
      first.resolve(jsonResponse({ items: [search({ title: 'Результат для а' })] }));
      await first.promise;
    });

    expect(hasText('Результат для а')).toBe(false);
  });

  it('AC22: clearing the field while a request is in flight → hint, the late response is not shown', async () => {
    const first = deferred<Response>();
    mockApi({ [searchKey('а')]: () => first.promise });
    renderAt(ADD);
    type('а');
    enter();
    await expectText('Ищем…');

    type('');
    await expectText(HINT);
    await act(async () => {
      first.resolve(jsonResponse({ items: [search({ title: 'Запоздавший' })] }));
      await first.promise;
    });

    expect(hasText('Запоздавший')).toBe(false);
    expect(hasText(HINT)).toBe(true);
  });
});
