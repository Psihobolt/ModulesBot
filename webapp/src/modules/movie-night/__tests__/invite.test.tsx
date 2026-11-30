import { act, cleanup, fireEvent, screen, waitFor, within } from '@testing-library/react';
import { readFileSync } from 'node:fs';
import { join } from 'node:path';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { fakeTelegram, pressMainWhenReady, tg } from '../../../platform/__tests__/fakeTelegram';
import { deferred, expectText, hasText, jsonResponse } from '../../../platform/__tests__/testUtils';
import { LINK, inviteLink, lastMain, localIso, makeGroup, mockApi, problem, renderAt } from './helpers';

vi.mock('../../../platform/telegram', async () => ({
  telegram: (await import('../../../platform/__tests__/fakeTelegram')).fakeTelegram,
}));

// Спека 011, TEST-5: AC-13..AC-16 (экран группы). copyText проверяется отдельно (platform/__tests__/clipboard.test.ts).
const SHARE_TEXT = 'Присоединяйся к группе «Мы с Петей» в Киновечере';
const POST = 'POST /movienight/groups/g1/invites';
const GET = 'GET /movienight/groups/g1';
const COPY_OK = 'Ссылка скопирована. Действует до 21:40.';
const COPY_FAILED = 'Не удалось скопировать — выделите ссылку и скопируйте вручную. Действует до 21:40.';
const SHARED = 'Ссылка действует до 21:40.';
const DISABLED = 'Ссылка-приглашение недоступна';
const ACTION_FAILED = 'Не удалось выполнить действие. Попробуйте ещё раз.';
const BOT_LINK = 'https://t.me/MovieNightBot?start=movienight_join_AB12cd34EF';

class FakeClipboardItem {
  constructor(readonly data: Record<string, Promise<Blob> | Blob>) {}
}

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
const invite = (over = {}) => jsonResponse(inviteLink(over));

/** Рабочий буфер: ClipboardItem + clipboard.write + writeText. */
function clipboardOk() {
  const write = vi.fn((items: unknown) => {
    void items;
    return Promise.resolve();
  });
  const writeText = vi.fn((text: string) => {
    void text;
    return Promise.resolve();
  });
  vi.stubGlobal('ClipboardItem', FakeClipboardItem);
  vi.stubGlobal('navigator', { clipboard: { write, writeText } });
  return { write, writeText };
}

/** Буфер, который ничего не может: нет navigator.clipboard, execCommand возвращает false. */
function clipboardBroken() {
  vi.stubGlobal('ClipboardItem', undefined);
  vi.stubGlobal('navigator', {});
  const exec = vi.fn(() => false);
  Object.defineProperty(document, 'execCommand', { configurable: true, writable: true, value: exec });
  return exec;
}

async function blobText(blob: Blob): Promise<string> {
  if (typeof blob.text === 'function') return blob.text();
  return new Promise((resolve, reject) => {
    const reader = new FileReader();
    reader.onload = () => resolve(String(reader.result));
    reader.onerror = () => reject(reader.error);
    reader.readAsText(blob);
  });
}

async function openGroup(me: number, handlers: Record<string, Response | (() => Response | Promise<Response>)> = {}) {
  const api = mockApi({ [GET]: group(me), ...handlers });
  renderAt('/movienight/groups/g1');
  await expectText('Участники');
  return api;
}

const copyBtn = () => screen.getByRole('button', { name: 'Скопировать ссылку' });
const shareBtn = () => screen.getByRole('button', { name: 'Поделиться' });

describe('Блок «Пригласить в группу» (AC-13)', () => {
  it.each([
    ['owner', 0],
    ['non-owner', 1],
  ])('AC13: %s sees heading after members, creation hint with lifetime, copy and share buttons and no link text', async (_n, me) => {
    const api = await openGroup(me);

    const heading = screen.getByRole('heading', { name: 'Пригласить в группу' });
    const members = screen.getByRole('heading', { name: 'Участники' });
    expect(members.compareDocumentPosition(heading) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
    const block = heading.closest('section') as HTMLElement;
    expect(block).not.toBeNull();
    expect(within(block).getByText('Ссылка создаётся при нажатии и действует 10 минут.')).toBeInTheDocument();
    expect(within(block).getByRole('button', { name: 'Скопировать ссылку' })).toBeEnabled();
    expect(within(block).getByRole('button', { name: 'Поделиться' })).toBeEnabled();
    // ссылки на экране нет и запросов на создание до нажатия нет
    expect(hasText('t.me')).toBe(false);
    expect(hasText('startapp')).toBe(false);
    expect(hasText('movienight_join_')).toBe(false);
    expect(api.count('POST', '/movienight/groups/g1/invites')).toBe(0);
    await waitFor(() => expect(tg.mainText).toBe('Пригласить'));
  });

  it('AC13: "Новая ссылка-приглашение" is absent for everyone, owner-only buttons stay for the owner', async () => {
    await openGroup(0);
    expect(screen.queryByText('Новая ссылка-приглашение')).toBeNull();
    expect(screen.getByText('Переименовать')).toBeInTheDocument();
    expect(screen.getByText('Выйти из группы')).toBeInTheDocument();
    cleanup();

    await openGroup(1);
    expect(screen.queryByText('Новая ссылка-приглашение')).toBeNull();
    expect(screen.queryByText('Переименовать')).toBeNull();
  });

  it.each([
    [1, '1 минуту'],
    [2, '2 минуты'],
    [5, '5 минут'],
    [11, '11 минут'],
    [21, '21 минуту'],
    [22, '22 минуты'],
    [60, '60 минут'],
    [1440, '1440 минут'],
  ])('AC13: lifetimeMinutes %i is written as "%s" (plural)', async (minutes, phrase) => {
    mockApi({ [GET]: group(1, { invites: { enabled: true, lifetimeMinutes: minutes } }) });
    renderAt('/movienight/groups/g1');

    await expectText(`Ссылка создаётся при нажатии и действует ${phrase}.`);
  });

  it.each([
    ['owner', 0],
    ['non-owner', 1],
  ])('AC13: invites disabled (%s) -> "Ссылка-приглашение недоступна", no block, no buttons, no MainButton', async (_n, me) => {
    mockApi({ [GET]: group(me, { invites: { enabled: false, lifetimeMinutes: 10 } }) });
    renderAt('/movienight/groups/g1');

    await expectText(DISABLED);
    expect(screen.queryByRole('heading', { name: 'Пригласить в группу' })).toBeNull();
    expect(screen.queryByText('Скопировать ссылку')).toBeNull();
    expect(screen.queryByText('Поделиться')).toBeNull();
    expect(hasText('Ссылка создаётся при нажатии')).toBe(false);
    await waitFor(() => expect(tg.mainVisible).toBe(false));
  });

  it('AC13: botLink never reaches the screen', async () => {
    const api = await openGroup(1, { [POST]: invite() });
    clipboardOk();

    fireEvent.click(copyBtn());
    await expectText(COPY_OK);

    expect(api.count('POST', '/movienight/groups/g1/invites')).toBe(1);
    expect(hasText(BOT_LINK)).toBe(false);
    expect(hasText('?start=')).toBe(false);
  });
});

describe('«Скопировать ссылку» (AC-14)', () => {
  it('AC14: control — the test time zone is fixed and is not UTC', () => {
    expect(new Date('2026-01-15T11:40:00Z').getHours()).toBe(21);
    expect(localIso(21, 40)).toBe('2026-01-15T11:40:00.000Z');
  });

  it('AC14: in the click handler, before any await, the request starts and clipboard.write gets a ClipboardItem with a text promise', async () => {
    const { write, writeText } = clipboardOk();
    const post = deferred<Response>();
    const api = await openGroup(1, { [POST]: () => post.promise });
    expect(api.count('POST', '/movienight/groups/g1/invites')).toBe(0);

    fireEvent.click(copyBtn());

    // Синхронно после клика: запрос ушёл, запись в буфер уже вызвана, а ответ сервера ещё не пришёл.
    expect(api.count('POST', '/movienight/groups/g1/invites')).toBe(1);
    expect(write).toHaveBeenCalledTimes(1);
    const items = write.mock.calls[0]![0] as FakeClipboardItem[];
    expect(items).toHaveLength(1);
    expect(items[0]).toBeInstanceOf(FakeClipboardItem);
    const promised = items[0]!.data['text/plain']!;
    expect(promised).toBeInstanceOf(Promise);
    expect(hasText('Ссылка скопирована')).toBe(false);

    await act(async () => {
      post.resolve(invite());
      await post.promise;
    });

    await expectText(COPY_OK);
    expect(await blobText(await promised)).toBe(LINK);
    expect(writeText).not.toHaveBeenCalled();
    expect(fakeTelegram.haptic.notification).toHaveBeenCalledTimes(1);
    expect(fakeTelegram.haptic.notification).toHaveBeenCalledWith('success');
    expect(screen.getByRole('status')).toHaveTextContent(COPY_OK);
    expect(fakeTelegram.shareUrl).not.toHaveBeenCalled();
    // ссылка копируется, но не показывается
    expect(hasText(LINK)).toBe(false);
  });

  it.each([
    [7, 5, '07:05'],
    [0, 0, '00:00'],
    [23, 59, '23:59'],
    [13, 9, '13:09'],
  ])('AC14: expiresAt %i:%i of the device is shown as %s (24h, leading zeros)', async (h, m, label) => {
    clipboardOk();
    await openGroup(1, { [POST]: invite({ expiresAt: localIso(h, m) }) });

    fireEvent.click(copyBtn());

    await expectText(`Ссылка скопирована. Действует до ${label}.`);
  });

  it('AC14: each press creates a new invite (no reuse of the previous link)', async () => {
    clipboardOk();
    let n = 0;
    const api = await openGroup(1, {
      [POST]: () => {
        n += 1;
        return invite({ code: `Code${n}`, miniAppLink: `${LINK}_${n}` });
      },
    });

    fireEvent.click(copyBtn());
    await waitFor(() => expect(copyBtn()).toBeEnabled());
    await expectText('Ссылка скопирована');
    fireEvent.click(copyBtn());
    await waitFor(() => expect(api.count('POST', '/movienight/groups/g1/invites')).toBe(2));
    await waitFor(() => expect(copyBtn()).toBeEnabled());
  });

  it('AC14: copy fails everywhere -> manual hint with expiry, the link in a fallback block, "Скопировать ещё раз", no haptic', async () => {
    clipboardBroken();
    await openGroup(1, { [POST]: invite() });

    fireEvent.click(copyBtn());

    await expectText(COPY_FAILED);
    expect(hasText('Ссылка скопирована')).toBe(false);
    const linkEls = screen.getAllByText(LINK);
    expect(linkEls).toHaveLength(1);
    expect(linkEls[0]!.textContent).toBe(LINK);
    expect(screen.getByRole('button', { name: 'Скопировать ещё раз' })).toBeEnabled();
    expect(fakeTelegram.haptic.notification).not.toHaveBeenCalled();
  });

  it('AC14: fallback link element is selectable, monospace and wraps (CSS of the module, non-empty)', async () => {
    clipboardBroken();
    await openGroup(1, { [POST]: invite() });
    fireEvent.click(copyBtn());
    await expectText(COPY_FAILED);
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

  it('AC14: "Скопировать ещё раз" calls copyText(string) synchronously in the press, without a new request; success -> success text and haptic', async () => {
    clipboardBroken();
    const api = await openGroup(1, { [POST]: invite() });
    fireEvent.click(copyBtn());
    await expectText(COPY_FAILED);
    const { writeText } = clipboardOk();

    fireEvent.click(screen.getByRole('button', { name: 'Скопировать ещё раз' }));

    expect(writeText).toHaveBeenCalledTimes(1);   // синхронно, до await
    expect(writeText).toHaveBeenCalledWith(LINK);
    await expectText(COPY_OK);
    expect(fakeTelegram.haptic.notification).toHaveBeenCalledWith('success');
    expect(api.count('POST', '/movienight/groups/g1/invites')).toBe(1);
  });

  it('AC14: "Скопировать ещё раз" that fails again keeps the manual hint and does not call haptic', async () => {
    clipboardBroken();
    await openGroup(1, { [POST]: invite() });
    fireEvent.click(copyBtn());
    await expectText(COPY_FAILED);

    fireEvent.click(screen.getByRole('button', { name: 'Скопировать ещё раз' }));

    await waitFor(() => expect(document.execCommand).toHaveBeenCalledTimes(2));
    await expectText(COPY_FAILED);
    expect(screen.getAllByText(LINK)).toHaveLength(1);
    expect(fakeTelegram.haptic.notification).not.toHaveBeenCalled();
  });

  it('AC14: the fallback block disappears at the next "Скопировать ссылку"', async () => {
    clipboardBroken();
    await openGroup(1, { [POST]: invite() });
    fireEvent.click(copyBtn());
    await expectText(COPY_FAILED);
    clipboardOk();

    fireEvent.click(copyBtn());

    await expectText(COPY_OK);
    expect(hasText(LINK)).toBe(false);
    expect(screen.queryByRole('button', { name: 'Скопировать ещё раз' })).toBeNull();
  });

  it('AC14: the fallback block disappears at the next "Поделиться"', async () => {
    clipboardBroken();
    await openGroup(1, { [POST]: invite() });
    fireEvent.click(copyBtn());
    await expectText(COPY_FAILED);

    fireEvent.click(shareBtn());

    await expectText(SHARED);
    expect(hasText(LINK)).toBe(false);
    expect(screen.queryByRole('button', { name: 'Скопировать ещё раз' })).toBeNull();
    expect(hasText('Не удалось скопировать')).toBe(false);
  });

  it('AC14: API error -> the copy result is ignored: no success text, no fallback block, no haptic', async () => {
    const { write } = clipboardOk();
    await openGroup(1, { [POST]: problem(500, 'internal_error', 'Internal Server Error') });

    fireEvent.click(copyBtn());

    await expectText(ACTION_FAILED);
    expect(write).toHaveBeenCalledTimes(1);   // запись стартовала синхронно, её результат не показывается
    expect(hasText('Ссылка скопирована')).toBe(false);
    expect(hasText('Не удалось скопировать')).toBe(false);
    expect(screen.queryByRole('button', { name: 'Скопировать ещё раз' })).toBeNull();
    expect(fakeTelegram.haptic.notification).not.toHaveBeenCalled();
  });
});

describe('«Поделиться» и MainButton «Пригласить» (AC-15)', () => {
  it.each([
    ['owner', 0],
    ['non-owner', 1],
  ])('AC15: %s presses share -> POST invites, then shareUrl(miniAppLink, text) and the expiry text; no clipboard', async (_n, me) => {
    const { write, writeText } = clipboardOk();
    const post = deferred<Response>();
    const api = await openGroup(me, { [POST]: () => post.promise });

    fireEvent.click(shareBtn());

    expect(api.count('POST', '/movienight/groups/g1/invites')).toBe(1);
    expect(fakeTelegram.shareUrl).not.toHaveBeenCalled();   // сначала ответ сервера
    await act(async () => {
      post.resolve(invite());
      await post.promise;
    });

    await expectText(SHARED);
    expect(fakeTelegram.shareUrl).toHaveBeenCalledTimes(1);
    expect(fakeTelegram.shareUrl).toHaveBeenCalledWith(LINK, SHARE_TEXT);
    expect(write).not.toHaveBeenCalled();
    expect(writeText).not.toHaveBeenCalled();
    expect(fakeTelegram.haptic.notification).not.toHaveBeenCalled();
    expect(hasText(LINK)).toBe(false);
  });

  it('AC15: MainButton "Пригласить" creates a new invite and shares it', async () => {
    const api = await openGroup(1, { [POST]: invite() });

    await pressMainWhenReady('Пригласить');

    await expectText(SHARED);
    expect(api.count('POST', '/movienight/groups/g1/invites')).toBe(1);
    expect(fakeTelegram.shareUrl).toHaveBeenCalledWith(LINK, SHARE_TEXT);
  });

  it('AC15: group name with special characters goes into the share text as is', async () => {
    mockApi({ [GET]: group(1, { name: 'A&B «кино»?' }), [POST]: invite() });
    renderAt('/movienight/groups/g1');
    await expectText('Участники');

    fireEvent.click(shareBtn());

    await waitFor(() => expect(fakeTelegram.shareUrl).toHaveBeenCalledWith(LINK, 'Присоединяйся к группе «A&B «кино»?» в Киновечере'));
  });

  it('AC15: while createInvite is in flight copy and share are disabled, MainButton is loading and presses do not start a second request', async () => {
    const { write } = clipboardOk();
    const post = deferred<Response>();
    const api = await openGroup(1, { [POST]: () => post.promise });
    await waitFor(() => expect(lastMain()?.loading).toBeFalsy());

    fireEvent.click(shareBtn());

    await waitFor(() => expect(shareBtn()).toBeDisabled());
    expect(copyBtn()).toBeDisabled();
    await waitFor(() => expect(lastMain()?.loading).toBe(true));
    fireEvent.click(copyBtn());
    fireEvent.click(shareBtn());
    act(() => tg.pressMain());
    act(() => tg.pressMain());
    expect(api.count('POST', '/movienight/groups/g1/invites')).toBe(1);
    expect(write).not.toHaveBeenCalled();
    const again = screen.queryByRole('button', { name: 'Скопировать ещё раз' });
    if (again) expect(again).toBeDisabled();

    await act(async () => {
      post.resolve(invite());
      await post.promise;
    });

    await expectText(SHARED);
    await waitFor(() => expect(shareBtn()).toBeEnabled());
    expect(copyBtn()).toBeEnabled();
    await waitFor(() => expect(lastMain()?.loading).toBeFalsy());
    expect(api.count('POST', '/movienight/groups/g1/invites')).toBe(1);
    expect(fakeTelegram.shareUrl).toHaveBeenCalledTimes(1);
  });

  it('AC15: while the copy request is in flight the MainButton is loading and cannot start a second invite', async () => {
    clipboardOk();
    const post = deferred<Response>();
    const api = await openGroup(1, { [POST]: () => post.promise });

    fireEvent.click(copyBtn());
    await waitFor(() => expect(lastMain()?.loading).toBe(true));
    act(() => tg.pressMain());

    expect(api.count('POST', '/movienight/groups/g1/invites')).toBe(1);
    await act(async () => {
      post.resolve(invite());
      await post.promise;
    });
    await expectText(COPY_OK);
    expect(fakeTelegram.shareUrl).not.toHaveBeenCalled();
  });

  it('AC15: after a finished request the next press creates a second invite', async () => {
    const api = await openGroup(1, { [POST]: invite() });

    fireEvent.click(shareBtn());
    await expectText(SHARED);
    await waitFor(() => expect(shareBtn()).toBeEnabled());
    fireEvent.click(shareBtn());

    await waitFor(() => expect(api.count('POST', '/movienight/groups/g1/invites')).toBe(2));
    await waitFor(() => expect(fakeTelegram.shareUrl).toHaveBeenCalledTimes(2));
  });
});

describe('Ошибки createInvite (AC-16)', () => {
  const actions: [string, () => void][] = [
    ['copy', () => fireEvent.click(copyBtn())],
    ['share', () => fireEvent.click(shareBtn())],
    ['MainButton', () => act(() => tg.pressMain())],
  ];

  it.each(actions)('AC16: %s -> 404 group_not_found shows "Группа не найдена" with MainButton "К моим группам"', async (_n, press) => {
    clipboardOk();
    await openGroup(1, { [POST]: problem(404, 'movienight_group_not_found', 'Группа не найдена.') });
    await waitFor(() => expect(tg.mainText).toBe('Пригласить'));

    press();

    await expectText('Группа не найдена');
    await waitFor(() => expect(tg.mainText).toBe('К моим группам'));
    expect(fakeTelegram.shareUrl).not.toHaveBeenCalled();
  });

  it.each(actions)('AC16: %s -> 503 invites_disabled shows the message and reloads the group (block disappears)', async (_n, press) => {
    clipboardOk();
    let reloaded = false;
    const api = mockApi({
      [GET]: () => jsonResponse(makeGroup(1, reloaded ? { invites: { enabled: false, lifetimeMinutes: 10 } } : {})),
      [POST]: () => {
        reloaded = true;
        return problem(503, 'movienight_invites_disabled', 'Ссылка-приглашение недоступна.');
      },
    });
    renderAt('/movienight/groups/g1');
    await expectText('Участники');
    await waitFor(() => expect(tg.mainText).toBe('Пригласить'));

    press();

    await waitFor(() => expect(api.count('GET', '/movienight/groups/g1')).toBe(2));
    await waitFor(() => expect(screen.queryByRole('button', { name: 'Скопировать ссылку' })).toBeNull());
    expect(hasText(DISABLED)).toBe(true);
    await waitFor(() => expect(tg.mainVisible).toBe(false));
    expect(fakeTelegram.shareUrl).not.toHaveBeenCalled();
    expect(fakeTelegram.haptic.notification).not.toHaveBeenCalled();
  });

  it.each(actions)('AC16: %s -> 503 message is shown even before the reload finishes', async (_n, press) => {
    clipboardOk();
    await openGroup(1, { [POST]: problem(503, 'movienight_invites_disabled', 'x') });
    await waitFor(() => expect(tg.mainText).toBe('Пригласить'));

    press();

    await expectText(DISABLED);
  });

  const generic: [string, () => Response | Promise<Response>][] = [
    ['network error', () => Promise.reject(new TypeError('Failed to fetch'))],
    ['500', () => problem(500, 'internal_error', 'Internal Server Error')],
    ['403', () => problem(403, 'forbidden', 'Forbidden')],
    ['503 other code', () => problem(503, 'something_else', 'Unavailable')],
  ];

  it.each(generic)('AC16: %s -> ACTION_FAILED, screen stays and buttons are enabled again (share)', async (_n, fail) => {
    const api = await openGroup(1, { [POST]: fail });

    fireEvent.click(shareBtn());

    await expectText(ACTION_FAILED);
    expect(fakeTelegram.shareUrl).not.toHaveBeenCalled();
    expect(hasText('Участники')).toBe(true);
    await waitFor(() => expect(shareBtn()).toBeEnabled());
    expect(copyBtn()).toBeEnabled();
    await waitFor(() => expect(lastMain()?.loading).toBeFalsy());
    expect(api.count('GET', '/movienight/groups/g1')).toBe(1);
    expect(tg.mainText).toBe('Пригласить');
  });

  it.each(generic)('AC16: %s -> ACTION_FAILED and no success haptic (copy)', async (_n, fail) => {
    clipboardOk();
    await openGroup(1, { [POST]: fail });

    fireEvent.click(copyBtn());

    await expectText(ACTION_FAILED);
    expect(fakeTelegram.haptic.notification).not.toHaveBeenCalled();
    await waitFor(() => expect(copyBtn()).toBeEnabled());
  });
});
