import { cleanup, fireEvent, screen, waitFor } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { pressMainWhenReady, tg } from '../../../platform/__tests__/fakeTelegram';
import { expectText, hasText, jsonResponse } from '../../../platform/__tests__/testUtils';
import { entry, imageResponse, posterPath, stubObjectUrls } from './catalogHelpers';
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
  urls.restore();
  vi.unstubAllGlobals();
});

const COLLECTION = 'GET /movienight/collection';
const EMPTY_TEXT = 'В коллекции пока пусто. Добавьте фильмы и сериалы, которые хотите посмотреть.';

describe('Главная: пункт «Моя коллекция» (AC-20)', () => {
  it('AC20: item "Моя коллекция" with caption is shown BEFORE the "Мои группы" heading', async () => {
    mockApi({ 'GET /movienight/groups': jsonResponse([]) });
    renderAt('/movienight');

    await expectText('Мои группы');
    await expectText('Фильмы и сериалы, которые вы хотите посмотреть');
    const item = screen.getByText('Моя коллекция');
    const heading = screen.getByRole('heading', { name: 'Мои группы' });
    expect(item.compareDocumentPosition(heading) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
  });

  it('AC20: pressing the item navigates to /movienight/collection', async () => {
    mockApi({ 'GET /movienight/groups': jsonResponse([]), [COLLECTION]: jsonResponse([]) });
    const router = renderAt('/movienight');
    await expectText('Мои группы');

    fireEvent.click(screen.getByText('Моя коллекция'));

    await waitFor(() => expect(router.state.location.pathname).toBe('/movienight/collection'));
  });

  it('AC20: groups behaviour unchanged — MainButton "Создать группу", groups still listed', async () => {
    mockApi({
      'GET /movienight/groups': jsonResponse([{ id: 'a', name: 'Киноклуб', memberCount: 3, isOwner: true }]),
    });
    renderAt('/movienight');

    await expectText('Киноклуб');
    await waitFor(() => expect(tg.mainText).toBe('Создать группу'));
    expect(hasText('Моя коллекция')).toBe(true);
  });
});

describe('«Моя коллекция» (AC-21)', () => {
  it('AC21: loads GET /collection and shows heading, titles and "{Фильм|Сериал} · {год}" captions', async () => {
    const api = mockApi({
      [COLLECTION]: jsonResponse([
        entry({ titleId: 't2', kind: 'series', title: 'Во все тяжкие', year: 2008, posterFile: null }),
        entry({ titleId: 't1' }),
      ]),
    });
    renderAt('/movienight/collection');

    await expectText('Во все тяжкие');
    expect(screen.getByRole('heading', { name: 'Моя коллекция' })).toBeInTheDocument();
    expect(hasText('Матрица')).toBe(true);
    expect(hasText('Сериал · 2008')).toBe(true);
    expect(hasText('Фильм · 1999')).toBe(true);
    expect(api.count('GET', '/movienight/collection')).toBe(1);
    // порядок — как в ответе сервера (новые сверху)
    const text = document.body.textContent ?? '';
    expect(text.indexOf('Во все тяжкие')).toBeLessThan(text.indexOf('Матрица'));
    expect(hasText(EMPTY_TEXT)).toBe(false);
  });

  it('AC21: year = null → caption without " · {год}"', async () => {
    mockApi({ [COLLECTION]: jsonResponse([entry({ year: null, kind: 'series', title: 'Без года' })]) });
    renderAt('/movienight/collection');

    await expectText('Без года');
    expect(hasText('Сериал')).toBe(true);
    expect(hasText('Сериал ·')).toBe(false);
    expect(hasText('·')).toBe(false);
  });

  it('AC21: empty collection shows the exact empty text', async () => {
    mockApi({ [COLLECTION]: jsonResponse([]) });
    renderAt('/movienight/collection');

    await expectText(EMPTY_TEXT);
    expect(screen.getByRole('heading', { name: 'Моя коллекция' })).toBeInTheDocument();
  });

  it('AC21: MainButton "Добавить" (empty and non-empty) navigates to /movienight/collection/add', async () => {
    for (const body of [[], [entry()]]) {
      cleanup();
      tg.reset();
      mockApi({ [COLLECTION]: jsonResponse(body) });
      const router = renderAt('/movienight/collection');
      await waitFor(() => expect(hasText('Загрузка…')).toBe(false));

      await pressMainWhenReady('Добавить');

      await waitFor(() => expect(router.state.location.pathname).toBe('/movienight/collection/add'));
    }
  });

  it('AC21: pressing an item opens /movienight/titles/{titleId}', async () => {
    mockApi({ [COLLECTION]: jsonResponse([entry({ titleId: 'abc-7' })]) });
    const router = renderAt('/movienight/collection');
    await expectText('Матрица');

    fireEvent.click(screen.getByText('Матрица'));

    await waitFor(() => expect(router.state.location.pathname).toBe('/movienight/titles/abc-7'));
  });

  it('AC21: while loading shows "Загрузка…"', async () => {
    mockApi({ [COLLECTION]: () => new Promise<Response>(() => {}) });
    renderAt('/movienight/collection');

    await expectText('Загрузка…');
  });

  it('AC21: network error → "Не удалось загрузить данные." and MainButton "Повторить" that reloads', async () => {
    let attempt = 0;
    const api = mockApi({
      [COLLECTION]: () => {
        attempt += 1;
        if (attempt === 1) throw new TypeError('network down');
        return jsonResponse([entry()]);
      },
    });
    renderAt('/movienight/collection');

    await expectText('Не удалось загрузить данные.');
    await pressMainWhenReady('Повторить');

    await expectText('Матрица');
    expect(api.count('GET', '/movienight/collection')).toBe(2);
  });

  it('AC21: 5xx shows the load error screen with "Повторить"', async () => {
    mockApi({ [COLLECTION]: problem(500, 'internal_error', 'Internal') });
    renderAt('/movienight/collection');

    await expectText('Не удалось загрузить данные.');
    await waitFor(() => expect(tg.mainText).toBe('Повторить'));
  });

  it('AC21: poster w154 requested for items with posterFile only', async () => {
    const api = mockApi({
      [COLLECTION]: jsonResponse([entry({ titleId: 't1', posterFile: 'abc123.jpg' }), entry({ titleId: 't2', title: 'Без постера', posterFile: null })]),
      [`GET ${posterPath('w154', 'abc123.jpg')}`]: () => imageResponse(),
    });
    renderAt('/movienight/collection');

    await expectText('Без постера');
    await waitFor(() => expect(document.querySelector('img')).not.toBeNull());
    expect(api.count('GET', posterPath('w154', 'abc123.jpg'))).toBe(1);
    expect(api.calls.filter((c) => c.path.startsWith('/movienight/posters/')).length).toBe(1);
    expect(hasText('Нет постера')).toBe(true);
  });
});
