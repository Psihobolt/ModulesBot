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
