import { act, cleanup, fireEvent, screen, waitFor, within } from '@testing-library/react';
import { readFileSync, readdirSync } from 'node:fs';
import { join } from 'node:path';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { fakeTelegram, pressMainWhenReady, tg } from '../../../platform/__tests__/fakeTelegram';
import { deferred, expectText, hasText, jsonResponse } from '../../../platform/__tests__/testUtils';
import { LINK, makeGroup, mockApi, renderAt } from './helpers';

vi.mock('../../../platform/telegram', async () => ({
  telegram: (await import('../../../platform/__tests__/fakeTelegram')).fakeTelegram,
}));

// Spec 010, TEST-3: AC-3..AC-7 (экран группы). copyText проверяется отдельно (platform/__tests__/clipboard.test.ts).
const SHARE_TEXT = 'Присоединяйся к группе «Мы с Петей» в Киновечере';
const COPY_OK = 'Ссылка скопирована';
const COPY_FAILED = 'Не удалось скопировать — выделите ссылку и скопируйте вручную';
const NEW_CODE_LINK = 'https://t.me/MovieNightBot/app?startapp=movienight_join_NEWcode123';
const BOT_LINK = 'https://t.me/MovieNightBot?start=movienight_join_AB12cd34EF';

let openSpy: ReturnType<typeof vi.spyOn>;
const href = window.location.href;
let originalExec: unknown;
let hadExec = false;

beforeEach(() => {
  tg.reset();
  openSpy = vi.spyOn(window, 'open').mockImplementation(() => null);
  hadExec = 'execCommand' in document;
  originalExec = (document as unknown as Record<string, unknown>).execCommand;
});
afterEach(() => {
  expect(openSpy).not.toHaveBeenCalled();
  expect(window.location.href).toBe(href);
  openSpy.mockRestore();
  cleanup();
  vi.unstubAllGlobals();
  if (hadExec) Object.defineProperty(document, 'execCommand', { configurable: true, writable: true, value: originalExec });
  else delete (document as unknown as Record<string, unknown>).execCommand;
});

const group = (meIndex: number, over = {}) => jsonResponse(makeGroup(meIndex, over));
const clipboardOk = () => {
  const writeText = vi.fn(() => Promise.resolve());
  vi.stubGlobal('navigator', { clipboard: { writeText } });
  return writeText;
};

describe('Блок «Ссылка-приглашение» (AC-3)', () => {
  it.each([
    ['owner', 0],
    ['non-owner', 1],
  ])('AC3: %s sees heading after members, link text char by char, copy and share buttons', async (_n, me) => {
    mockApi({ 'GET /movienight/groups/g1': group(me) });
    renderAt('/movienight/groups/g1');
    await expectText('Участники');

    const heading = screen.getByRole('heading', { name: 'Ссылка-приглашение' });
    const members = screen.getByRole('heading', { name: 'Участники' });
    expect(members.compareDocumentPosition(heading) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();

    const linkEls = screen.getAllByText(LINK);
    expect(linkEls).toHaveLength(1);
    expect(linkEls[0]!.textContent).toBe(LINK);
    const block = heading.closest('section') as HTMLElement;
    expect(block).not.toBeNull();
    expect(block.contains(linkEls[0]!)).toBe(true);
    expect(within(block).getByRole('button', { name: 'Скопировать ссылку' })).toBeEnabled();
    expect(within(block).getByRole('button', { name: 'Поделиться' })).toBeEnabled();
    await waitFor(() => expect(tg.mainText).toBe('Пригласить'));
  });

  it('AC3: owner-only buttons stay for the owner and are absent for a non-owner (004 AC-25/26)', async () => {
    mockApi({ 'GET /movienight/groups/g1': group(0) });
    renderAt('/movienight/groups/g1');
    await expectText('Участники');
    for (const t of ['Переименовать', 'Новая ссылка-приглашение', 'Выйти из группы']) {
      expect(screen.getByText(t)).toBeInTheDocument();
    }
    cleanup();

    mockApi({ 'GET /movienight/groups/g1': group(1) });
    renderAt('/movienight/groups/g1');
    await expectText('Участники');
    expect(screen.queryByText('Переименовать')).toBeNull();
    expect(screen.queryByText('Новая ссылка-приглашение')).toBeNull();
    expect(screen.getByText('Выйти из группы')).toBeInTheDocument();
  });

  it('AC3: botLink is not shown in the Mini App', async () => {
    mockApi({ 'GET /movienight/groups/g1': group(1) });
    renderAt('/movienight/groups/g1');
    await expectText('Участники');

    expect(hasText(BOT_LINK)).toBe(false);
    expect(hasText('?start=')).toBe(false);
  });

  it('AC3: link element is selectable, monospace and wraps (CSS of the module, non-empty)', async () => {
    mockApi({ 'GET /movienight/groups/g1': group(1) });
    renderAt('/movienight/groups/g1');
    await expectText('Участники');
    const cls = screen.getByText(LINK).className.split(/\s+/)[0]!;
    expect(cls).not.toBe('');

    // Vitest подменяет импорт CSS пустой строкой, поэтому читаем файл через fs.
    const css = readFileSync(join(import.meta.dirname, '..', 'movie-night.css'), 'utf8');
    expect(css.length).toBeGreaterThan(100);
    const rule = new RegExp(`\\.${cls}\\s*\\{([^}]*)\\}`).exec(css)?.[1];
    expect(rule, `нет правила .${cls} в movie-night.css`).toBeDefined();
    expect(rule).toMatch(/user-select:\s*all/);
    expect(rule).toMatch(/font-family:[^;]*(monospace|ui-monospace)/);
    expect(rule).toMatch(/overflow-wrap:\s*(anywhere|break-word)|word-break:\s*break-all/);
    expect(rule).not.toMatch(/overflow-x:\s*(auto|scroll)|white-space:\s*nowrap/);
  });

  it('AC3: MainButton "Пригласить" still shares the link (004 AC-25)', async () => {
    mockApi({ 'GET /movienight/groups/g1': group(1) });
    renderAt('/movienight/groups/g1');
    await expectText('Участники');

    await pressMainWhenReady('Пригласить');

    expect(fakeTelegram.shareUrl).toHaveBeenCalledWith(LINK, SHARE_TEXT);
  });
});

describe('«Скопировать ссылку» (AC-4)', () => {
  it('AC4: success -> copyText value is miniAppLink, notice and success haptic, no API calls besides load', async () => {
    const writeText = clipboardOk();
    const api = mockApi({ 'GET /movienight/groups/g1': group(1) });
    renderAt('/movienight/groups/g1');
    await expectText('Участники');
    const before = api.calls.length;

    fireEvent.click(screen.getByRole('button', { name: 'Скопировать ссылку' }));

    await expectText(COPY_OK);
    expect(screen.getByRole('status')).toHaveTextContent(COPY_OK);
    expect(writeText).toHaveBeenCalledWith(LINK);
    expect(fakeTelegram.haptic.notification).toHaveBeenCalledTimes(1);
    expect(fakeTelegram.haptic.notification).toHaveBeenCalledWith('success');
    expect(api.calls).toHaveLength(before);
  });

  it('AC4: clipboard rejected but execCommand succeeds -> success (fallback through copyText)', async () => {
    vi.stubGlobal('navigator', { clipboard: { writeText: vi.fn(() => Promise.reject(new Error('denied'))) } });
    const exec = vi.fn(() => true);
    Object.defineProperty(document, 'execCommand', { configurable: true, writable: true, value: exec });
    mockApi({ 'GET /movienight/groups/g1': group(1) });
    renderAt('/movienight/groups/g1');
    await expectText('Участники');

    fireEvent.click(screen.getByRole('button', { name: 'Скопировать ссылку' }));

    await expectText(COPY_OK);
    expect(exec).toHaveBeenCalledWith('copy');
    expect(fakeTelegram.haptic.notification).toHaveBeenCalledWith('success');
  });

  it('AC4: copy fails everywhere -> manual hint, no success text, no haptic', async () => {
    vi.stubGlobal('navigator', {});
    Object.defineProperty(document, 'execCommand', { configurable: true, writable: true, value: vi.fn(() => false) });
    const api = mockApi({ 'GET /movienight/groups/g1': group(1) });
    renderAt('/movienight/groups/g1');
    await expectText('Участники');
    const before = api.calls.length;

    fireEvent.click(screen.getByRole('button', { name: 'Скопировать ссылку' }));

    await expectText(COPY_FAILED);
    expect(hasText(COPY_OK)).toBe(false);
    expect(fakeTelegram.haptic.notification).not.toHaveBeenCalled();
    expect(api.calls).toHaveLength(before);
  });

  it('AC4: the module source does not touch navigator.clipboard or document.execCommand directly', () => {
    const dir = join(import.meta.dirname, '..');
    const files = [...readdirSync(join(dir, 'screens')).map((f) => join(dir, 'screens', f)), join(dir, 'api.ts'), join(dir, 'routes.tsx'), join(dir, 'useLoad.ts')];
    expect(files.length).toBeGreaterThan(4);
    const group = readFileSync(join(dir, 'screens', 'GroupScreen.tsx'), 'utf8');
    expect(group.length).toBeGreaterThan(500);
    for (const f of files) {
      const src = readFileSync(f, 'utf8');
      expect(src, f).not.toMatch(/navigator\.clipboard/);
      expect(src, f).not.toMatch(/execCommand/);
    }
    expect(group).toMatch(/copyText/);
  });
});

describe('«Поделиться» (AC-5)', () => {
  it.each([
    ['owner', 0],
    ['non-owner', 1],
  ])('AC5: %s presses share -> telegram.shareUrl(miniAppLink, text), no window.open', async (_n, me) => {
    mockApi({ 'GET /movienight/groups/g1': group(me) });
    renderAt('/movienight/groups/g1');
    await expectText('Участники');

    fireEvent.click(screen.getByRole('button', { name: 'Поделиться' }));

    expect(fakeTelegram.shareUrl).toHaveBeenCalledTimes(1);
    expect(fakeTelegram.shareUrl).toHaveBeenCalledWith(LINK, SHARE_TEXT);
    expect(fakeTelegram.haptic.notification).not.toHaveBeenCalled();
  });

  it('AC5: group name with special characters goes into the share text as is', async () => {
    mockApi({ 'GET /movienight/groups/g1': group(1, { name: 'A&B «кино»?' }) });
    renderAt('/movienight/groups/g1');
    await expectText('Участники');

    fireEvent.click(screen.getByRole('button', { name: 'Поделиться' }));

    expect(fakeTelegram.shareUrl).toHaveBeenCalledWith(LINK, 'Присоединяйся к группе «A&B «кино»?» в Киновечере');
  });
});

describe('Ссылки нет (AC-6)', () => {
  const noLink = { invite: { code: 'AB12cd34EF', miniAppLink: null, botLink: null } };

  it.each([
    ['non-owner', 1],
    ['owner', 0],
  ])('AC6: %s, miniAppLink null -> unavailable text, no block, no copy/share, MainButton hidden', async (_n, me) => {
    mockApi({ 'GET /movienight/groups/g1': group(me, noLink) });
    renderAt('/movienight/groups/g1');

    await expectText('Ссылка-приглашение недоступна');
    expect(screen.queryByRole('heading', { name: 'Ссылка-приглашение' })).toBeNull();
    expect(screen.queryByText('Скопировать ссылку')).toBeNull();
    expect(screen.queryByText('Поделиться')).toBeNull();
    await waitFor(() => expect(tg.mainVisible).toBe(false));
  });

  it('AC6: owner keeps "Новая ссылка-приглашение"; after reissue with a link the block appears', async () => {
    tg.setConfirmResult(true);
    const api = mockApi({
      'GET /movienight/groups/g1': group(0, noLink),
      'POST /movienight/groups/g1/invite': jsonResponse({ code: 'NEWcode123', miniAppLink: NEW_CODE_LINK, botLink: null }),
    });
    renderAt('/movienight/groups/g1');
    await expectText('Ссылка-приглашение недоступна');

    fireEvent.click(screen.getByText('Новая ссылка-приглашение'));

    await expectText('Создана новая ссылка');
    expect(api.count('POST', '/movienight/groups/g1/invite')).toBe(1);
    expect(screen.getAllByText(NEW_CODE_LINK)).toHaveLength(1);
    expect(hasText('Ссылка-приглашение недоступна')).toBe(false);
  });
});

describe('Перевыпуск (AC-7)', () => {
  it('AC7: after reissue the new link replaces the old one; copy, share and MainButton use the new link', async () => {
    tg.setConfirmResult(true);
    const writeText = clipboardOk();
    mockApi({
      'GET /movienight/groups/g1': group(0),
      'POST /movienight/groups/g1/invite': jsonResponse({ code: 'NEWcode123', miniAppLink: NEW_CODE_LINK, botLink: null }),
    });
    renderAt('/movienight/groups/g1');
    await expectText('Участники');

    fireEvent.click(screen.getByText('Новая ссылка-приглашение'));
    await expectText('Создана новая ссылка');

    expect(screen.getAllByText(NEW_CODE_LINK)).toHaveLength(1);
    expect(hasText(LINK)).toBe(false);
    expect(hasText('AB12cd34EF')).toBe(false);

    fireEvent.click(screen.getByRole('button', { name: 'Скопировать ссылку' }));
    await waitFor(() => expect(writeText).toHaveBeenCalledWith(NEW_CODE_LINK));
    expect(writeText).not.toHaveBeenCalledWith(LINK);

    fireEvent.click(screen.getByRole('button', { name: 'Поделиться' }));
    expect(fakeTelegram.shareUrl).toHaveBeenLastCalledWith(NEW_CODE_LINK, SHARE_TEXT);

    await pressMainWhenReady('Пригласить');
    expect(fakeTelegram.shareUrl).toHaveBeenLastCalledWith(NEW_CODE_LINK, SHARE_TEXT);
    expect(fakeTelegram.shareUrl).not.toHaveBeenCalledWith(LINK, expect.anything());
  });

  it('AC7: while the reissue request is in flight, copy and share are disabled and the old link is not sent', async () => {
    tg.setConfirmResult(true);
    const writeText = clipboardOk();
    const post = deferred<Response>();
    mockApi({
      'GET /movienight/groups/g1': group(0),
      'POST /movienight/groups/g1/invite': () => post.promise as unknown as Response,
    });
    renderAt('/movienight/groups/g1');
    await expectText('Участники');

    fireEvent.click(screen.getByText('Новая ссылка-приглашение'));

    await waitFor(() => expect(screen.getByRole('button', { name: 'Скопировать ссылку' })).toBeDisabled());
    expect(screen.getByRole('button', { name: 'Поделиться' })).toBeDisabled();
    fireEvent.click(screen.getByRole('button', { name: 'Скопировать ссылку' }));
    fireEvent.click(screen.getByRole('button', { name: 'Поделиться' }));
    expect(writeText).not.toHaveBeenCalled();
    expect(fakeTelegram.shareUrl).not.toHaveBeenCalled();

    await act(async () => {
      post.resolve(jsonResponse({ code: 'NEWcode123', miniAppLink: NEW_CODE_LINK, botLink: null }));
      await post.promise;
    });

    await expectText('Создана новая ссылка');
    await waitFor(() => expect(screen.getByRole('button', { name: 'Скопировать ссылку' })).toBeEnabled());
    expect(screen.getByRole('button', { name: 'Поделиться' })).toBeEnabled();
  });

  it('AC7: reissue fails with 500 -> generic error, old link stays, buttons enabled again', async () => {
    tg.setConfirmResult(true);
    mockApi({
      'GET /movienight/groups/g1': group(0),
      'POST /movienight/groups/g1/invite': new Response(JSON.stringify({ title: 'x', status: 500, code: 'boom' }), {
        status: 500,
        headers: { 'Content-Type': 'application/problem+json' },
      }),
    });
    renderAt('/movienight/groups/g1');
    await expectText('Участники');

    fireEvent.click(screen.getByText('Новая ссылка-приглашение'));

    await waitFor(() => expect(hasText('Создана новая ссылка')).toBe(false));
    await waitFor(() => expect(screen.getByRole('status')).toBeInTheDocument());
    expect(screen.getAllByText(LINK)).toHaveLength(1);
    await waitFor(() => expect(screen.getByRole('button', { name: 'Скопировать ссылку' })).toBeEnabled());
  });

  it('AC7: reissue declined -> no request, link unchanged', async () => {
    tg.setConfirmResult(false);
    const api = mockApi({ 'GET /movienight/groups/g1': group(0) });
    renderAt('/movienight/groups/g1');
    await expectText('Участники');

    fireEvent.click(screen.getByText('Новая ссылка-приглашение'));

    await waitFor(() => expect(fakeTelegram.showConfirm).toHaveBeenCalled());
    expect(api.calls.filter((c) => c.method === 'POST')).toHaveLength(0);
    expect(screen.getAllByText(LINK)).toHaveLength(1);
  });
});
