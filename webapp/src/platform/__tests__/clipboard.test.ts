import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { copyText } from '../clipboard';

// 010 AC-8: copyText. Реальное окружение jsdom; подменяются только navigator.clipboard и document.execCommand.
const TEXT = 'https://t.me/MovieNightBot/app?startapp=movienight_join_AB12cd34EF';

type ExecSpy = ReturnType<typeof vi.fn>;
let originalExec: unknown;
let hadExec: boolean;

function setExec(impl: ExecSpy | undefined): void {
  Object.defineProperty(document, 'execCommand', { configurable: true, writable: true, value: impl });
}

/** Что было в textarea в момент вызова execCommand и было ли оно выделено/readonly. */
function execProbe(result: boolean | 'throw') {
  const seen: { value: string; readOnly: boolean; inDom: boolean; selected: string; command: string }[] = [];
  const fn = vi.fn((command: string) => {
    const area = document.querySelector('textarea');
    seen.push({
      command,
      value: area?.value ?? '',
      readOnly: area?.readOnly ?? false,
      inDom: area !== null && document.body.contains(area),
      selected: area ? area.value.slice(area.selectionStart, area.selectionEnd) : '',
    });
    if (result === 'throw') throw new Error('exec boom');
    return result;
  });
  setExec(fn);
  return { fn, seen };
}

beforeEach(() => {
  hadExec = 'execCommand' in document;
  originalExec = (document as unknown as Record<string, unknown>).execCommand;
});

afterEach(() => {
  vi.unstubAllGlobals();
  if (hadExec) setExec(originalExec as ExecSpy);
  else delete (document as unknown as Record<string, unknown>).execCommand;
  document.body.innerHTML = '';
});

describe('copyText (AC-8)', () => {
  it('AC8: navigator.clipboard.writeText resolves -> true, fallback is not used', async () => {
    const writeText = vi.fn(() => Promise.resolve());
    vi.stubGlobal('navigator', { clipboard: { writeText } });
    const { fn } = execProbe(true);

    await expect(copyText(TEXT)).resolves.toBe(true);

    expect(writeText).toHaveBeenCalledTimes(1);
    expect(writeText).toHaveBeenCalledWith(TEXT);
    expect(fn).not.toHaveBeenCalled();
    expect(document.querySelector('textarea')).toBeNull();
  });

  it('AC8: no navigator.clipboard + execCommand true -> true, textarea has the text, readonly, selected, in DOM during the call', async () => {
    vi.stubGlobal('navigator', {});
    const { fn, seen } = execProbe(true);

    await expect(copyText(TEXT)).resolves.toBe(true);

    expect(fn).toHaveBeenCalledWith('copy');
    expect(seen).toHaveLength(1);
    expect(seen[0]).toMatchObject({ command: 'copy', value: TEXT, readOnly: true, inDom: true, selected: TEXT });
    expect(document.querySelector('textarea')).toBeNull();
  });

  it('AC8: clipboard without writeText -> fallback', async () => {
    vi.stubGlobal('navigator', { clipboard: {} });
    const { fn } = execProbe(true);

    await expect(copyText(TEXT)).resolves.toBe(true);
    expect(fn).toHaveBeenCalledTimes(1);
  });

  it('AC8: no navigator.clipboard + execCommand false -> false, textarea removed', async () => {
    vi.stubGlobal('navigator', {});
    const { fn } = execProbe(false);

    await expect(copyText(TEXT)).resolves.toBe(false);

    expect(fn).toHaveBeenCalledTimes(1);
    expect(document.querySelector('textarea')).toBeNull();
  });

  it('AC8: rejected writeText promise -> fallback; fallback true -> true', async () => {
    const writeText = vi.fn(() => Promise.reject(new Error('denied')));
    vi.stubGlobal('navigator', { clipboard: { writeText } });
    const { fn, seen } = execProbe(true);

    await expect(copyText(TEXT)).resolves.toBe(true);

    expect(writeText).toHaveBeenCalledTimes(1);
    expect(fn).toHaveBeenCalledTimes(1);
    expect(seen[0]?.value).toBe(TEXT);
    expect(document.querySelector('textarea')).toBeNull();
  });

  it('AC8: rejected writeText + execCommand false -> false (never rejects)', async () => {
    vi.stubGlobal('navigator', { clipboard: { writeText: vi.fn(() => Promise.reject(new Error('denied'))) } });
    execProbe(false);

    await expect(copyText(TEXT)).resolves.toBe(false);
    expect(document.querySelector('textarea')).toBeNull();
  });

  it('AC8: writeText throws synchronously -> fallback is used', async () => {
    vi.stubGlobal('navigator', {
      clipboard: {
        writeText: vi.fn(() => {
          throw new Error('sync boom');
        }),
      },
    });
    const { fn } = execProbe(true);

    await expect(copyText(TEXT)).resolves.toBe(true);
    expect(fn).toHaveBeenCalledTimes(1);
  });

  it('AC8: execCommand throws -> false, no rejection, textarea removed', async () => {
    vi.stubGlobal('navigator', {});
    execProbe('throw');

    await expect(copyText(TEXT)).resolves.toBe(false);
    expect(document.querySelector('textarea')).toBeNull();
  });

  it('AC8: execCommand absent -> false, textarea removed', async () => {
    vi.stubGlobal('navigator', {});
    delete (document as unknown as Record<string, unknown>).execCommand;
    expect('execCommand' in document).toBe(false);

    await expect(copyText(TEXT)).resolves.toBe(false);
    expect(document.querySelector('textarea')).toBeNull();
  });

  it('AC8: focus returns to the previously active element after every fallback outcome', async () => {
    vi.stubGlobal('navigator', {});
    const input = document.createElement('input');
    document.body.appendChild(input);

    for (const outcome of [true, false, 'throw'] as const) {
      input.focus();
      expect(document.activeElement).toBe(input);
      execProbe(outcome);

      await copyText(TEXT);

      expect(document.activeElement).toBe(input);
      expect(document.querySelectorAll('textarea')).toHaveLength(0);
    }
  });

  it('AC8: the textarea is moved out of the visible area', async () => {
    vi.stubGlobal('navigator', {});
    let style: CSSStyleDeclaration | null = null;
    setExec(
      vi.fn(() => {
        style = document.querySelector('textarea')?.style ?? null;
        return true;
      }),
    );

    await copyText(TEXT);

    expect(style).not.toBeNull();
    const s = style as unknown as CSSStyleDeclaration;
    expect(s.position).toBe('fixed');
    expect(parseInt(s.top, 10) < 0 || parseInt(s.left, 10) < 0).toBe(true);
  });
});

// 011 AC-17: copyText(string | Promise<string>). ClipboardItem в jsdom нет — подменяется минимальным классом;
// остальное окружение (document, execCommand, фокус) реальное.
describe('copyText с промисом (011 AC-17)', () => {
  class FakeClipboardItem {
    constructor(readonly data: Record<string, Promise<Blob> | Blob>) {}
  }

  const blobText = async (blob: Blob): Promise<string> =>
    typeof blob.text === 'function'
      ? blob.text()
      : new Promise((resolve, reject) => {
          const reader = new FileReader();
          reader.onload = () => resolve(String(reader.result));
          reader.onerror = () => reject(reader.error);
          reader.readAsText(blob);
        });

  function stubClipboard(opts: { write?: 'ok' | 'reject' | 'throw' | 'absent'; writeText?: 'ok' | 'reject' | 'absent'; item?: boolean } = {}) {
    const { write: w = 'ok', writeText: wt = 'ok', item = true } = opts;
    const write = vi.fn((items: unknown) => {
      void items;
      if (w === 'throw') throw new Error('sync write boom');
      return w === 'reject' ? Promise.reject(new Error('denied')) : Promise.resolve();
    });
    const writeText = vi.fn((text: string) => {
      void text;
      return wt === 'reject' ? Promise.reject(new Error('denied')) : Promise.resolve();
    });
    const clipboard: Record<string, unknown> = {};
    if (w !== 'absent') clipboard.write = write;
    if (wt !== 'absent') clipboard.writeText = writeText;
    vi.stubGlobal('navigator', { clipboard });
    vi.stubGlobal('ClipboardItem', item ? FakeClipboardItem : undefined);
    return { write, writeText };
  }

  it('AC17: clipboard.write is called synchronously with a ClipboardItem of a text/plain promise, before the text is known', async () => {
    const { write, writeText } = stubClipboard();
    const { fn } = execProbe(true);
    let resolveText!: (v: string) => void;
    const text = new Promise<string>((resolve) => {
      resolveText = resolve;
    });

    const result = copyText(text);

    expect(write).toHaveBeenCalledTimes(1);   // до любого await
    const items = write.mock.calls[0]![0] as FakeClipboardItem[];
    expect(items).toHaveLength(1);
    expect(items[0]).toBeInstanceOf(FakeClipboardItem);
    expect(Object.keys(items[0]!.data)).toEqual(['text/plain']);
    const blobPromise = items[0]!.data['text/plain']!;
    expect(blobPromise).toBeInstanceOf(Promise);

    resolveText(TEXT);

    await expect(result).resolves.toBe(true);
    const blob = await blobPromise;
    expect(blob.type).toBe('text/plain');
    expect(await blobText(blob)).toBe(TEXT);
    expect(writeText).not.toHaveBeenCalled();
    expect(fn).not.toHaveBeenCalled();
  });

  it('AC17: an already resolved promise also goes through ClipboardItem exactly once', async () => {
    const { write, writeText } = stubClipboard();

    await expect(copyText(Promise.resolve(TEXT))).resolves.toBe(true);

    expect(write).toHaveBeenCalledTimes(1);
    expect(writeText).not.toHaveBeenCalled();
  });

  it('AC17: a plain string keeps the 010 behaviour: writeText only, clipboard.write is not used', async () => {
    const { write, writeText } = stubClipboard();

    await expect(copyText(TEXT)).resolves.toBe(true);

    expect(writeText).toHaveBeenCalledWith(TEXT);
    expect(write).not.toHaveBeenCalled();
  });

  it('AC17: no ClipboardItem -> waits for the text, then writeText(text)', async () => {
    const { write, writeText } = stubClipboard({ item: false });
    let resolveText!: (v: string) => void;
    const result = copyText(new Promise<string>((resolve) => (resolveText = resolve)));

    expect(write).not.toHaveBeenCalled();
    expect(writeText).not.toHaveBeenCalled();
    resolveText(TEXT);

    await expect(result).resolves.toBe(true);
    expect(writeText).toHaveBeenCalledTimes(1);
    expect(writeText).toHaveBeenCalledWith(TEXT);
    expect(write).not.toHaveBeenCalled();
  });

  it('AC17: ClipboardItem present but clipboard.write absent -> writeText after the text', async () => {
    const { writeText } = stubClipboard({ write: 'absent' });

    await expect(copyText(Promise.resolve(TEXT))).resolves.toBe(true);

    expect(writeText).toHaveBeenCalledWith(TEXT);
  });

  it.each(['reject', 'throw'] as const)('AC17: clipboard.write %s -> falls back to writeText(text)', async (mode) => {
    const { write, writeText } = stubClipboard({ write: mode });

    await expect(copyText(Promise.resolve(TEXT))).resolves.toBe(true);

    expect(write).toHaveBeenCalledTimes(1);
    expect(writeText).toHaveBeenCalledTimes(1);
    expect(writeText).toHaveBeenCalledWith(TEXT);
  });

  it('AC17: write rejected and writeText rejected -> execCommand with the text in a textarea, then true', async () => {
    stubClipboard({ write: 'reject', writeText: 'reject' });
    const { fn, seen } = execProbe(true);

    await expect(copyText(Promise.resolve(TEXT))).resolves.toBe(true);

    expect(fn).toHaveBeenCalledTimes(1);
    expect(seen[0]).toMatchObject({ command: 'copy', value: TEXT, readOnly: true, inDom: true, selected: TEXT });
    expect(document.querySelector('textarea')).toBeNull();
  });

  it('AC17: nothing works (no clipboard API, execCommand false) -> false and the textarea is removed', async () => {
    vi.stubGlobal('navigator', {});
    vi.stubGlobal('ClipboardItem', undefined);
    execProbe(false);

    await expect(copyText(Promise.resolve(TEXT))).resolves.toBe(false);

    expect(document.querySelector('textarea')).toBeNull();
  });

  it('AC17: rejected text promise -> false, no writing method with text is called, never rejects', async () => {
    const { write, writeText } = stubClipboard();
    const { fn } = execProbe(true);

    await expect(copyText(Promise.reject(new Error('server said no')))).resolves.toBe(false);

    expect(writeText).not.toHaveBeenCalled();
    expect(fn).not.toHaveBeenCalled();
    expect(document.querySelector('textarea')).toBeNull();
    // допустимо, что write стартовал синхронно с промисом-обёрткой, но текст в буфер не попадает
    for (const call of write.mock.calls) {
      const blob = (call[0] as FakeClipboardItem[])[0]!.data['text/plain'];
      await expect(Promise.resolve(blob)).rejects.toBeDefined();
    }
  });

  it('AC17: rejected text promise without ClipboardItem -> false and nothing is written', async () => {
    const { writeText } = stubClipboard({ item: false });
    const { fn } = execProbe(true);

    await expect(copyText(Promise.reject(new Error('boom')))).resolves.toBe(false);

    expect(writeText).not.toHaveBeenCalled();
    expect(fn).not.toHaveBeenCalled();
  });

  it('AC17: write rejects AND text promise rejects -> still false and no rejection', async () => {
    const { writeText } = stubClipboard({ write: 'reject' });

    await expect(copyText(Promise.reject(new Error('boom')))).resolves.toBe(false);

    expect(writeText).not.toHaveBeenCalled();
  });

  it('AC17: focus returns to the previously active element after the execCommand fallback of a promise', async () => {
    vi.stubGlobal('navigator', {});
    vi.stubGlobal('ClipboardItem', undefined);
    const input = document.createElement('input');
    document.body.appendChild(input);

    for (const outcome of [true, false, 'throw'] as const) {
      input.focus();
      execProbe(outcome);

      await copyText(Promise.resolve(TEXT));

      expect(document.activeElement).toBe(input);
      expect(document.querySelectorAll('textarea')).toHaveLength(0);
    }
  });
});
