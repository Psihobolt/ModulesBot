// Копирование текста в буфер обмена. У Telegram WebApp нет API записи в буфер,
// поэтому: navigator.clipboard -> запасной document.execCommand('copy') -> false.
// Функция никогда не отклоняет промис.

function legacyCopy(text: string): boolean {
  const previous = document.activeElement instanceof HTMLElement ? document.activeElement : null;
  let area: HTMLTextAreaElement | null = null;
  try {
    area = document.createElement('textarea');
    area.value = text;
    area.readOnly = true;
    area.setAttribute('aria-hidden', 'true');
    area.style.position = 'fixed';
    area.style.top = '-1000px';
    area.style.left = '-1000px';
    area.style.opacity = '0';
    document.body.appendChild(area);
    area.focus();
    area.select();
    area.setSelectionRange(0, text.length);
    // execCommand устарел, но поддерживается WebView; в jsdom его может не быть.
    if (typeof document.execCommand !== 'function') return false;
    return document.execCommand('copy') === true;
  } catch {
    return false;
  } finally {
    area?.remove();
    try {
      previous?.focus();
    } catch {
      // фокус вернуть не удалось — не критично
    }
  }
}

async function copyString(text: string): Promise<boolean> {
  try {
    if (typeof navigator !== 'undefined' && typeof navigator.clipboard?.writeText === 'function') {
      await navigator.clipboard.writeText(text);
      return true;
    }
  } catch {
    // переходим к запасному способу
  }
  return legacyCopy(text);
}

/**
 * Для промиса `clipboard.write` с `ClipboardItem` вызывается синхронно, до любого await: так сохраняется
 * transient user activation (Safari/iOS WebView), даже если текст приходит с сервера.
 */
export async function copyText(text: string | Promise<string>): Promise<boolean> {
  if (typeof text === 'string') return copyString(text);

  let written: Promise<void> | null = null;
  try {
    if (
      typeof ClipboardItem !== 'undefined' &&
      typeof navigator !== 'undefined' &&
      typeof navigator.clipboard?.write === 'function'
    ) {
      const blob = Promise.resolve(text).then((t) => new Blob([t], { type: 'text/plain' }));
      blob.catch(() => {}); // отказ учитывается ниже; не оставляем необработанный промис
      written = navigator.clipboard.write([new ClipboardItem({ 'text/plain': blob })]);
      written.catch(() => {});
    }
  } catch {
    written = null;
  }

  let value: string;
  try {
    value = await text;
  } catch {
    return false;
  }
  if (written) {
    try {
      await written;
      return true;
    } catch {
      // переходим к цепочке writeText -> execCommand
    }
  }
  return copyString(value);
}
