import { act, cleanup, fireEvent, screen, waitFor } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { fakeTelegram, pressMainWhenReady, tg } from '../../../platform/__tests__/fakeTelegram';
import { deferred, expectText, hasText, jsonResponse } from '../../../platform/__tests__/testUtils';
import { ADDED_AT, ADDED_AT_LOCAL, entry, imageResponse, posterPath, stubObjectUrls, title } from './catalogHelpers';
import { lastMain, mockApi, problem, renderAt } from './helpers';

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
  urls.restore();
  vi.unstubAllGlobals();
});

const TMDB = 'GET /movienight/catalog/tmdb/movie/603';
const BY_ID = 'GET /movienight/catalog/titles/t1';
const PUT = 'PUT /movienight/collection/t1';
const DEL = 'DELETE /movienight/collection/t1';
const ACTION_FAILED = 'Не удалось выполнить действие. Попробуйте ещё раз.';
const ROUTES = [
  ['/movienight/catalog/tmdb/movie/603', TMDB],
  ['/movienight/titles/t1', BY_ID],
] as const;

describe('Карточка тайтла: содержимое (AC-23)', () => {
  it.each(ROUTES)('AC23: %s loads the title and shows heading, original title, caption, genres, runtime, overview, TMDB credit', async (path, key) => {
    const api = mockApi({ [key]: jsonResponse(title()) });
    renderAt(path);

    expect(await screen.findByRole('heading', { name: 'Матрица' })).toBeInTheDocument();
    expect(hasText('The Matrix')).toBe(true);
    expect(hasText('Фильм · 1999')).toBe(true);
    expect(hasText('Боевик, Фантастика')).toBe(true);
    expect(hasText('2 ч 16 мин')).toBe(true);
    expect(hasText('Программист Нео узнаёт правду о мире.')).toBe(true);
    expect(hasText('Данные: TMDB')).toBe(true);
    expect(api.calls.filter((c) => c.method === 'GET' && !c.path.startsWith('/movienight/posters')).length).toBe(1);
  });

  it('AC23: the poster is requested as w342', async () => {
    const api = mockApi({ [BY_ID]: jsonResponse(title()), [`GET ${posterPath('w342', 'abc123.jpg')}`]: () => imageResponse() });
    renderAt('/movienight/titles/t1');

    await waitFor(() => expect(document.querySelector('img')).not.toBeNull());
    expect(api.count('GET', posterPath('w342', 'abc123.jpg'))).toBe(1);
    expect(api.calls.some((c) => c.path.includes('/w154/'))).toBe(false);
  });

  it('AC23: original title equal to the title (char by char) is not shown twice; different case counts as different', async () => {
    mockApi({ [BY_ID]: jsonResponse(title({ title: 'Joker', originalTitle: 'Joker' })) });
    renderAt('/movienight/titles/t1');
    await screen.findByRole('heading', { name: 'Joker' });
    expect(document.body.textContent?.match(/Joker/g)).toHaveLength(1);
    cleanup();

    mockApi({ [BY_ID]: jsonResponse(title({ title: 'Joker', originalTitle: 'JOKER' })) });
    renderAt('/movienight/titles/t1');
    await screen.findByRole('heading', { name: 'Joker' });
    expect(hasText('JOKER')).toBe(true);
  });

  it('AC23: null fields → no lines: no original title, genres, runtime, overview, year', async () => {
    mockApi({
      [BY_ID]: jsonResponse(
        title({ originalTitle: null, year: null, genres: [], runtimeMinutes: null, overview: null, posterFile: null }),
      ),
    });
    renderAt('/movienight/titles/t1');

    await screen.findByRole('heading', { name: 'Матрица' });
    expect(hasText('мин')).toBe(false);
    expect(hasText(' ч')).toBe(false);
    expect(hasText('Боевик')).toBe(false);
    expect(hasText('The Matrix')).toBe(false);
    expect(hasText('null')).toBe(false);
    expect(hasText('undefined')).toBe(false);
    expect(hasText('Фильм ·')).toBe(false);
    expect(hasText('Фильм')).toBe(true);
    expect(hasText('Данные: TMDB')).toBe(true);
    expect(hasText('Нет постера')).toBe(true);
  });

  it.each([
    [136, '2 ч 16 мин', /(?<!\d )\d+ мин(?! )/],
    [120, '2 ч', /\d+ мин|ч \d/],
    [60, '1 ч', /\d+ мин|ч \d/],
    [61, '1 ч 1 мин', null],
    [200, '3 ч 20 мин', null],
    [45, '45 мин', /\d ч/],
    [59, '59 мин', /\d ч/],
    [5, '5 мин', /\d ч/],
  ] as const)('AC23: movie runtime %i min is shown as "%s"', async (minutes, text, forbidden) => {
    mockApi({ [BY_ID]: jsonResponse(title({ runtimeMinutes: minutes })) });
    renderAt('/movienight/titles/t1');

    await screen.findByRole('heading', { name: 'Матрица' });
    const body = document.body.textContent ?? '';
    expect(body, `«${text}» не найден в «${body}»`).toContain(text);
    // Для 136 «16 мин» входит в строку целиком, поэтому запрет проверяем только для коротких форм.
    if (forbidden !== null && minutes !== 136) expect(body).not.toMatch(forbidden);
    if (minutes === 120 || minutes === 60) expect(body).not.toContain(' 0 мин');
  });

  it('AC23: series shows "Серия ~{n} мин" and the season count, no movie runtime', async () => {
    mockApi({
      [BY_ID]: jsonResponse(
        title({ kind: 'series', title: 'Во все тяжкие', originalTitle: 'Breaking Bad', year: 2008, runtimeMinutes: null, episodeRuntimeMinutes: 47, seasonCount: 5 }),
      ),
    });
    renderAt('/movienight/titles/t1');

    await screen.findByRole('heading', { name: 'Во все тяжкие' });
    expect(hasText('Сериал · 2008')).toBe(true);
    expect(hasText('Серия ~47 мин')).toBe(true);
    expect(hasText('5 сезонов')).toBe(true);
    expect(hasText('Breaking Bad')).toBe(true);
  });

  it.each([
    [1, '1 сезон'],
    [2, '2 сезона'],
    [3, '3 сезона'],
    [4, '4 сезона'],
    [5, '5 сезонов'],
    [11, '11 сезонов'],
    [12, '12 сезонов'],
    [14, '14 сезонов'],
    [20, '20 сезонов'],
    [21, '21 сезон'],
    [22, '22 сезона'],
    [25, '25 сезонов'],
    [101, '101 сезон'],
    [111, '111 сезонов'],
  ])('AC23: %i seasons → "%s"', async (n, text) => {
    mockApi({ [BY_ID]: jsonResponse(title({ kind: 'series', seasonCount: n, runtimeMinutes: null })) });
    renderAt('/movienight/titles/t1');

    await screen.findByRole('heading', { name: 'Матрица' });
    expect(document.body.textContent).toContain(text);
    const wrongForms = ['сезон', 'сезона', 'сезонов'].filter((w) => w !== text.split(' ')[1]);
    for (const wrong of wrongForms) expect(document.body.textContent).not.toMatch(new RegExp(`(?<![\\d])${n} ${wrong}(?![а-я])`));
  });

  it('AC23: series without episode runtime/seasons shows neither line', async () => {
    mockApi({ [BY_ID]: jsonResponse(title({ kind: 'series', runtimeMinutes: null, episodeRuntimeMinutes: null, seasonCount: null })) });
    renderAt('/movienight/titles/t1');

    await screen.findByRole('heading', { name: 'Матрица' });
    expect(hasText('Серия')).toBe(false);
    expect(hasText('сезон')).toBe(false);
  });

  it('AC23: while loading shows "Загрузка…"', async () => {
    mockApi({ [BY_ID]: () => new Promise<Response>(() => {}) });
    renderAt('/movienight/titles/t1');

    await expectText('Загрузка…');
  });

  it.each(ROUTES)('AC23: %s — 404 title_not_found → "Тайтл не найден" and MainButton "К коллекции" (replace)', async (path, key) => {
    mockApi({ [key]: problem(404, 'movienight_title_not_found', 'Фильм или сериал не найден.') });
    const router = renderAt('/movienight/collection', path);

    await expectText('Тайтл не найден');
    await pressMainWhenReady('К коллекции');

    await waitFor(() => expect(router.state.location.pathname).toBe('/movienight/collection'));
    expect(router.state.historyAction).toBe('REPLACE');
  });

  it.each([
    [502, 'movienight_provider_unavailable', 'TMDB сейчас недоступен. Попробуйте позже.'],
    [503, 'movienight_catalog_disabled', 'Поиск фильмов не настроен.'],
  ])('AC23: %i %s shows the response title and MainButton "Повторить" which reloads', async (status, code, text) => {
    let attempt = 0;
    const api = mockApi({
      [TMDB]: () => {
        attempt += 1;
        return attempt === 1 ? problem(status, code, text) : jsonResponse(title());
      },
    });
    renderAt('/movienight/catalog/tmdb/movie/603');

    await expectText(text);
    expect(hasText('Не удалось загрузить данные.')).toBe(false);
    await pressMainWhenReady('Повторить');

    await screen.findByRole('heading', { name: 'Матрица' });
    expect(api.count('GET', '/movienight/catalog/tmdb/movie/603')).toBe(2);
  });

  it('AC23: network error / 500 → "Не удалось загрузить данные." with "Повторить"', async () => {
    mockApi({ [BY_ID]: problem(500, 'internal_error', 'Internal') });
    renderAt('/movienight/titles/t1');

    await expectText('Не удалось загрузить данные.');
    await waitFor(() => expect(tg.mainText).toBe('Повторить'));
    cleanup();
    tg.reset();

    mockApi({
      [BY_ID]: () => {
        throw new TypeError('down');
      },
    });
    renderAt('/movienight/titles/t1');
    await expectText('Не удалось загрузить данные.');
    await waitFor(() => expect(tg.mainText).toBe('Повторить'));
  });
});

describe('Карточка: добавление в коллекцию (AC-24)', () => {
  const added = (over: { added?: boolean } = {}) => jsonResponse({ added: over.added ?? true, item: entry({ addedAt: ADDED_AT }) });

  it.each(ROUTES)('AC24: %s — not in collection → MainButton "Добавить в коллекцию", no delete button', async (path, key) => {
    mockApi({ [key]: jsonResponse(title()) });
    renderAt(path);

    await screen.findByRole('heading', { name: 'Матрица' });
    await waitFor(() => expect(tg.mainText).toBe('Добавить в коллекцию'));
    expect(screen.queryByRole('button', { name: 'Удалить из коллекции' })).toBeNull();
    expect(hasText('В вашей коллекции с')).toBe(false);
  });

  it('AC24: press → PUT, then "Добавлено в коллекцию", haptic success and the card switches to "in collection" with addedAt from the response', async () => {
    const api = mockApi({ [BY_ID]: jsonResponse(title()), [PUT]: added() });
    renderAt('/movienight/titles/t1');
    await pressMainWhenReady('Добавить в коллекцию');

    await expectText('Добавлено в коллекцию');
    expect(api.count('PUT', '/movienight/collection/t1')).toBe(1);
    expect(fakeTelegram.haptic.notification).toHaveBeenCalledWith('success');
    expect(hasText(`В вашей коллекции с ${ADDED_AT_LOCAL}`)).toBe(true);
    expect(screen.getByRole('button', { name: 'Удалить из коллекции' })).toBeInTheDocument();
    await waitFor(() => expect(tg.mainVisible).toBe(false));
  });

  it('AC24: PUT carries no body', async () => {
    const api = mockApi({ [BY_ID]: jsonResponse(title()), [PUT]: added() });
    renderAt('/movienight/titles/t1');
    await pressMainWhenReady('Добавить в коллекцию');

    await expectText('Добавлено в коллекцию');
    expect(api.calls.find((c) => c.method === 'PUT')?.body).toBeUndefined();
  });

  it('AC24: added = false → "Уже в вашей коллекции" (no success haptic) and the card switches to "in collection"', async () => {
    mockApi({ [BY_ID]: jsonResponse(title()), [PUT]: added({ added: false }) });
    renderAt('/movienight/titles/t1');
    await pressMainWhenReady('Добавить в коллекцию');

    await expectText('Уже в вашей коллекции');
    expect(hasText('Добавлено в коллекцию')).toBe(false);
    expect(fakeTelegram.haptic.notification).not.toHaveBeenCalled();
    expect(hasText(`В вашей коллекции с ${ADDED_AT_LOCAL}`)).toBe(true);
    expect(screen.getByRole('button', { name: 'Удалить из коллекции' })).toBeInTheDocument();
  });

  it('AC24: while the request runs MainButton is loading and a second press sends no second request', async () => {
    const pending = deferred<Response>();
    const api = mockApi({ [BY_ID]: jsonResponse(title()), [PUT]: () => pending.promise });
    renderAt('/movienight/titles/t1');
    await pressMainWhenReady('Добавить в коллекцию');
    await waitFor(() => expect(lastMain()?.loading).toBe(true));

    act(() => tg.pressMain());
    act(() => tg.pressMain());
    await act(async () => {
      pending.resolve(added());
      await pending.promise;
    });

    await expectText('Добавлено в коллекцию');
    expect(api.count('PUT', '/movienight/collection/t1')).toBe(1);
  });

  it('AC24: two presses in the same tick (before re-render) still send one request', async () => {
    const pending = deferred<Response>();
    const api = mockApi({ [BY_ID]: jsonResponse(title()), [PUT]: () => pending.promise });
    renderAt('/movienight/titles/t1');
    await waitFor(() => expect(tg.mainText).toBe('Добавить в коллекцию'));
    await waitFor(() => expect(tg.mainHandlerCount).toBeGreaterThan(0));

    act(() => {
      tg.pressMain();
      tg.pressMain();
    });
    await act(async () => {
      pending.resolve(added());
      await pending.promise;
    });

    await expectText('Добавлено в коллекцию');
    expect(api.count('PUT', '/movienight/collection/t1')).toBe(1);
  });

  it.each([
    [409, 'movienight_collection_limit', 'В коллекции может быть не больше 1000 фильмов и сериалов.'],
    [404, 'movienight_title_not_found', 'Фильм или сериал не найден.'],
  ])('AC24: %i %s shows the response title; MainButton is available again', async (status, code, text) => {
    mockApi({ [BY_ID]: jsonResponse(title()), [PUT]: problem(status, code, text) });
    renderAt('/movienight/titles/t1');
    await pressMainWhenReady('Добавить в коллекцию');

    await expectText(text);
    expect(hasText('Добавлено в коллекцию')).toBe(false);
    await waitFor(() => expect(lastMain()?.loading).toBeFalsy());
    expect(tg.mainText).toBe('Добавить в коллекцию');
  });

  it.each([
    ['500', () => problem(500, 'internal_error', 'Internal')],
    ['network', () => { throw new TypeError('down'); }],
    ['unknown code', () => problem(418, 'weird', 'Чайник')],
  ])('AC24: %s → "Не удалось выполнить действие. Попробуйте ещё раз." and a retry is possible', async (_name, fail) => {
    let attempt = 0;
    const api = mockApi({
      [BY_ID]: jsonResponse(title()),
      [PUT]: () => {
        attempt += 1;
        return attempt === 1 ? (fail() as Response) : added();
      },
    });
    renderAt('/movienight/titles/t1');
    await pressMainWhenReady('Добавить в коллекцию');

    await expectText(ACTION_FAILED);
    expect(hasText('Чайник')).toBe(false);
    await waitFor(() => expect(lastMain()?.loading).toBeFalsy());
    await pressMainWhenReady('Добавить в коллекцию');

    await expectText('Добавлено в коллекцию');
    expect(api.count('PUT', '/movienight/collection/t1')).toBe(2);
    expect(hasText(ACTION_FAILED)).toBe(false);
  });

  it('AC24: the TMDB route adds by the loaded title id (not by the TMDB id)', async () => {
    const api = mockApi({ [TMDB]: jsonResponse(title({ id: 'uuid-42' })), 'PUT /movienight/collection/uuid-42': added() });
    renderAt('/movienight/catalog/tmdb/movie/603');
    await pressMainWhenReady('Добавить в коллекцию');

    await expectText('Добавлено в коллекцию');
    expect(api.count('PUT', '/movienight/collection/uuid-42')).toBe(1);
  });
});

describe('Карточка: удаление из коллекции (AC-25)', () => {
  const inCollection = () => jsonResponse(title({ inCollection: true, addedAt: ADDED_AT }));
  const history = ['/movienight/collection', '/movienight/titles/t1'] as const;

  it.each(ROUTES)('AC25: %s — in collection → "В вашей коллекции с ДД.ММ.ГГГГ" (local date), delete button, MainButton hidden', async (path, key) => {
    mockApi({ [key]: inCollection() });
    renderAt(path);

    await expectText(`В вашей коллекции с ${ADDED_AT_LOCAL}`);
    expect(screen.getByRole('button', { name: 'Удалить из коллекции' })).toBeEnabled();
    await waitFor(() => expect(tg.mainVisible).toBe(false));
  });

  it('AC25: confirm text is «Удалить «{title}» из коллекции?»; confirmed → DELETE, 204 → navigate(-1)', async () => {
    const api = mockApi({ [BY_ID]: inCollection(), [DEL]: () => new Response(null, { status: 204 }), 'GET /movienight/collection': jsonResponse([]) });
    const router = renderAt(...history);
    await expectText(`В вашей коллекции с ${ADDED_AT_LOCAL}`);

    fireEvent.click(screen.getByRole('button', { name: 'Удалить из коллекции' }));

    await waitFor(() => expect(router.state.location.pathname).toBe('/movienight/collection'));
    expect(fakeTelegram.showConfirm).toHaveBeenCalledWith('Удалить «Матрица» из коллекции?');
    expect(api.count('DELETE', '/movienight/collection/t1')).toBe(1);
  });

  it('AC25: 404 movienight_entry_not_found is treated as success → navigate(-1)', async () => {
    mockApi({
      [BY_ID]: inCollection(),
      [DEL]: problem(404, 'movienight_entry_not_found', 'Этого тайтла нет в вашей коллекции.'),
      'GET /movienight/collection': jsonResponse([]),
    });
    const router = renderAt(...history);
    await expectText(`В вашей коллекции с ${ADDED_AT_LOCAL}`);

    fireEvent.click(screen.getByRole('button', { name: 'Удалить из коллекции' }));

    await waitFor(() => expect(router.state.location.pathname).toBe('/movienight/collection'));
  });

  it('AC25: declined confirmation → no request, stays on the card', async () => {
    tg.setConfirmResult(false);
    const api = mockApi({ [BY_ID]: inCollection() });
    const router = renderAt(...history);
    await expectText(`В вашей коллекции с ${ADDED_AT_LOCAL}`);

    fireEvent.click(screen.getByRole('button', { name: 'Удалить из коллекции' }));

    await waitFor(() => expect(fakeTelegram.showConfirm).toHaveBeenCalledTimes(1));
    await act(async () => {});
    expect(api.count('DELETE', '/movienight/collection/t1')).toBe(0);
    expect(router.state.location.pathname).toBe('/movienight/titles/t1');
    expect(screen.getByRole('button', { name: 'Удалить из коллекции' })).toBeEnabled();
  });

  it('AC25: while the request runs the button is disabled; no second DELETE', async () => {
    const pending = deferred<Response>();
    const api = mockApi({ [BY_ID]: inCollection(), [DEL]: () => pending.promise, 'GET /movienight/collection': jsonResponse([]) });
    renderAt(...history);
    await expectText(`В вашей коллекции с ${ADDED_AT_LOCAL}`);
    const button = screen.getByRole('button', { name: 'Удалить из коллекции' });

    fireEvent.click(button);
    await waitFor(() => expect(button).toBeDisabled());
    fireEvent.click(button);
    await act(async () => {});
    expect(api.count('DELETE', '/movienight/collection/t1')).toBe(1);
    await act(async () => {
      pending.resolve(new Response(null, { status: 204 }));
      await pending.promise;
    });
  });

  it.each([
    ['500', () => problem(500, 'internal_error', 'Internal')],
    ['network', () => { throw new TypeError('down'); }],
  ])('AC25: %s error → "Не удалось выполнить действие. Попробуйте ещё раз.", stays on the card, button enabled again', async (_name, fail) => {
    mockApi({ [BY_ID]: inCollection(), [DEL]: () => fail() as Response });
    const router = renderAt(...history);
    await expectText(`В вашей коллекции с ${ADDED_AT_LOCAL}`);

    fireEvent.click(screen.getByRole('button', { name: 'Удалить из коллекции' }));

    await expectText(ACTION_FAILED);
    expect(router.state.location.pathname).toBe('/movienight/titles/t1');
    await waitFor(() => expect(screen.getByRole('button', { name: 'Удалить из коллекции' })).toBeEnabled());
    expect(tg.mainVisible).toBe(false);
  });

  it('AC25: after adding, the delete flow works on the same card (state AC-24 → AC-25)', async () => {
    const api = mockApi({
      [BY_ID]: jsonResponse(title()),
      [PUT]: jsonResponse({ added: true, item: entry({ addedAt: ADDED_AT }) }),
      [DEL]: () => new Response(null, { status: 204 }),
      'GET /movienight/collection': jsonResponse([]),
    });
    const router = renderAt(...history);
    await pressMainWhenReady('Добавить в коллекцию');
    await expectText(`В вашей коллекции с ${ADDED_AT_LOCAL}`);

    fireEvent.click(screen.getByRole('button', { name: 'Удалить из коллекции' }));

    await waitFor(() => expect(router.state.location.pathname).toBe('/movienight/collection'));
    expect(api.count('DELETE', '/movienight/collection/t1')).toBe(1);
  });
});
