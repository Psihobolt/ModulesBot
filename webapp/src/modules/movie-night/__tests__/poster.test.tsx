import { cleanup, screen, waitFor } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { tg } from '../../../platform/__tests__/fakeTelegram';
import { deferred, expectText, headerOf, jsonResponse } from '../../../platform/__tests__/testUtils';
import { entry, imageResponse, posterPath, stubObjectUrls, title } from './catalogHelpers';
import { mockApi, problem, renderAt } from './helpers';

vi.mock('../../../platform/telegram', async () => ({
  telegram: (await import('../../../platform/__tests__/fakeTelegram')).fakeTelegram,
}));

let urls: ReturnType<typeof stubObjectUrls>;
beforeEach(() => {
  tg.reset();
  tg.setInitData('query_id=AAH&user=%7B%22id%22%3A42%7D&auth_date=1&hash=abc');
  urls = stubObjectUrls();
});
afterEach(() => {
  cleanup();
  urls.restore();
  vi.unstubAllGlobals();
});

const BY_ID = 'GET /movienight/catalog/titles/t1';
const W342 = `GET ${posterPath('w342', 'abc123.jpg')}`;

describe('Постер (AC-26)', () => {
  it('AC26: loaded through the API client with Authorization: tma <initData> and shown via an object URL', async () => {
    const api = mockApi({ [BY_ID]: jsonResponse(title()), [W342]: () => imageResponse() });
    renderAt('/movienight/titles/t1');

    await waitFor(() => expect(document.querySelector('img')).not.toBeNull());
    expect(document.querySelector('img')!.getAttribute('src')).toBe(urls.created[0]);
    expect(urls.created).toHaveLength(1);
    const call = api.fetchMock.mock.calls.find((c) => String(c[0]) === `/api${posterPath('w342', 'abc123.jpg')}`)!;
    expect(call).toBeDefined();
    expect(headerOf(call[1], 'Authorization')).toBe('tma query_id=AAH&user=%7B%22id%22%3A42%7D&auth_date=1&hash=abc');
    expect(call[1]?.method ?? 'GET').toBe('GET');
  });

  it('AC26: the object URL is revoked on unmount', async () => {
    mockApi({ [BY_ID]: jsonResponse(title()), [W342]: () => imageResponse() });
    renderAt('/movienight/titles/t1');
    await waitFor(() => expect(document.querySelector('img')).not.toBeNull());
    expect(urls.revoked).toEqual([]);

    cleanup();

    expect(urls.revoked).toEqual(urls.created);
    expect(urls.created).toHaveLength(1);
  });

  it('AC26: unmounting before the poster arrives leaves no unreleased object URL', async () => {
    const pending = deferred<Response>();
    const api = mockApi({ [BY_ID]: jsonResponse(title()), [W342]: () => pending.promise });
    renderAt('/movienight/titles/t1');
    await waitFor(() => expect(api.count('GET', posterPath('w342', 'abc123.jpg'))).toBe(1));

    cleanup();
    pending.resolve(imageResponse());
    await pending.promise;
    await new Promise((r) => setTimeout(r, 0));

    expect(urls.created.filter((u) => !urls.revoked.includes(u))).toEqual([]);
  });

  it('AC26: posterFile = null → placeholder "Нет постера" and no poster request', async () => {
    const api = mockApi({ [BY_ID]: jsonResponse(title({ posterFile: null })) });
    renderAt('/movienight/titles/t1');

    await expectText('Нет постера');
    expect(document.querySelector('img')).toBeNull();
    expect(api.calls.filter((c) => c.path.startsWith('/movienight/posters/'))).toEqual([]);
    expect(urls.created).toEqual([]);
  });

  it.each([
    ['404 poster', () => problem(404, 'movienight_poster_not_found', 'Постер не найден.')],
    ['502 provider', () => problem(502, 'movienight_provider_unavailable', 'TMDB сейчас недоступен. Попробуйте позже.')],
    ['network', () => { throw new TypeError('down'); }],
  ])('AC26: %s → a placeholder instead of the image, the screen still works', async (_name, fail) => {
    const api = mockApi({ [BY_ID]: jsonResponse(title()), [W342]: () => fail() as Response });
    renderAt('/movienight/titles/t1');

    await screen.findByRole('heading', { name: 'Матрица' });
    await waitFor(() => expect(api.count('GET', posterPath('w342', 'abc123.jpg'))).toBe(1));
    await new Promise((r) => setTimeout(r, 0));
    expect(document.querySelector('img')).toBeNull();
    expect(urls.created).toEqual([]);
    expect(document.body.textContent).toContain('Матрица');
  });

  it('AC26: before the poster is loaded no image is rendered (placeholder of the same size class)', async () => {
    const pending = deferred<Response>();
    mockApi({ [BY_ID]: jsonResponse(title()), [W342]: () => pending.promise });
    renderAt('/movienight/titles/t1');

    await screen.findByRole('heading', { name: 'Матрица' });
    expect(document.querySelector('img')).toBeNull();
    pending.resolve(imageResponse());
    await waitFor(() => expect(document.querySelector('img')).not.toBeNull());
  });

  it('AC26: each collection item loads its own poster at w154 and every object URL is revoked on unmount', async () => {
    const api = mockApi({
      'GET /movienight/collection': jsonResponse([entry({ titleId: 'a', posterFile: 'a1.jpg' }), entry({ titleId: 'b', title: 'Второй', posterFile: 'b2.png' })]),
      [`GET ${posterPath('w154', 'a1.jpg')}`]: () => imageResponse(),
      [`GET ${posterPath('w154', 'b2.png')}`]: () => imageResponse(),
    });
    renderAt('/movienight/collection');

    await waitFor(() => expect(document.querySelectorAll('img')).toHaveLength(2));
    expect(api.count('GET', posterPath('w154', 'a1.jpg'))).toBe(1);
    expect(api.count('GET', posterPath('w154', 'b2.png'))).toBe(1);
    expect(new Set(urls.created).size).toBe(2);

    cleanup();

    expect([...urls.revoked].sort()).toEqual([...urls.created].sort());
  });
});
