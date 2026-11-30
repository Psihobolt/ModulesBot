import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { tg } from '../../../platform/__tests__/fakeTelegram';
import { headerOf, jsonResponse, stubFetch } from '../../../platform/__tests__/testUtils';
import { movieNightApi } from '../api';

vi.mock('../../../platform/telegram', async () => ({
  telegram: (await import('../../../platform/__tests__/fakeTelegram')).fakeTelegram,
}));

beforeEach(() => tg.reset());
afterEach(() => vi.unstubAllGlobals());

// FE-1 (012): методы клиента модуля и их маршруты (контракт API)
describe('movieNightApi: каталог и коллекция', () => {
  const lastCall = (fn: ReturnType<typeof stubFetch>) => {
    const [url, init] = fn.mock.calls.at(-1)!;
    return { url, method: (init?.method ?? 'GET').toUpperCase(), init };
  };

  it('AC22: search → GET /api/movienight/catalog/search?query=<encodeURIComponent>', async () => {
    const fetchMock = stubFetch(() => jsonResponse({ items: [] }));

    await expect(movieNightApi.search('a&b=c д/#?')).resolves.toEqual({ items: [] });

    const { url, method } = lastCall(fetchMock);
    expect(method).toBe('GET');
    expect(url).toBe('/api/movienight/catalog/search?query=' + encodeURIComponent('a&b=c д/#?'));
  });

  it.each([
    ['movie', '603'],
    ['series', '1396'],
  ] as const)('AC23: getTmdbTitle(%s, %s) → GET /catalog/tmdb/{kind}/{id}', async (kind, id) => {
    const fetchMock = stubFetch(() => jsonResponse({ id: 'x' }));

    await movieNightApi.getTmdbTitle(kind, id);

    expect(lastCall(fetchMock)).toMatchObject({ url: `/api/movienight/catalog/tmdb/${kind}/${id}`, method: 'GET' });
  });

  it('AC23: getTitle(id) → GET /catalog/titles/{id}', async () => {
    const fetchMock = stubFetch(() => jsonResponse({ id: 'x' }));

    await movieNightApi.getTitle('0f8fad5b-d9cb-469f-a165-70867728950e');

    expect(lastCall(fetchMock)).toMatchObject({
      url: '/api/movienight/catalog/titles/0f8fad5b-d9cb-469f-a165-70867728950e',
      method: 'GET',
    });
  });

  it('AC21: listCollection → GET /collection', async () => {
    const fetchMock = stubFetch(() => jsonResponse([]));

    await expect(movieNightApi.listCollection()).resolves.toEqual([]);

    expect(lastCall(fetchMock)).toMatchObject({ url: '/api/movienight/collection', method: 'GET' });
  });

  it('AC24: addToCollection(id) → PUT /collection/{id} without a body', async () => {
    const fetchMock = stubFetch(() => jsonResponse({ added: true, item: {} }));

    await movieNightApi.addToCollection('t-1');

    const call = lastCall(fetchMock);
    expect(call).toMatchObject({ url: '/api/movienight/collection/t-1', method: 'PUT' });
    expect(call.init?.body).toBeUndefined();
  });

  it('AC25: removeFromCollection(id) → DELETE /collection/{id}, 204 resolves to undefined', async () => {
    const fetchMock = stubFetch(() => new Response(null, { status: 204 }));

    await expect(movieNightApi.removeFromCollection('t-1')).resolves.toBeUndefined();

    expect(lastCall(fetchMock)).toMatchObject({ url: '/api/movienight/collection/t-1', method: 'DELETE' });
  });

  it.each([
    ['w154', 'abc123.jpg'],
    ['w342', 'bb1.png'],
  ] as const)('AC26: poster(%s, %s) → GET /posters/{size}/{file} through getBlob, returns a Blob', async (size, file) => {
    const fetchMock = stubFetch(() => new Response(new Uint8Array([9]), { headers: { 'Content-Type': 'image/png' } }));

    const blob = await movieNightApi.poster(size, file);

    expect(blob.constructor.name).toBe('Blob');
    expect(blob.size).toBe(1);
    const call = lastCall(fetchMock);
    expect(call.url).toBe(`/api/movienight/posters/${size}/${file}`);
    expect(headerOf(call.init, 'Authorization')).toMatch(/^tma /);
    expect(headerOf(call.init, 'Accept')).toBe('image/*');
  });
});
