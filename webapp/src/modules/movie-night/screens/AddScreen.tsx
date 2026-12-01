import { useEffect, useRef, useState, type ChangeEvent, type FormEvent, type ReactElement } from 'react';
import { useNavigate, useSearchParams } from 'react-router';
import { movieNightApi, type SearchItemDto } from '../api';
import { kindYear } from '../format';
import { Poster } from '../Poster';
import { toApiError } from '../useLoad';

const DEBOUNCE_MS = 500;
const HINT = 'Введите название фильма или сериала либо вставьте ссылку TMDB или IMDb.';
const SEARCH_FAILED = 'Не удалось выполнить поиск. Попробуйте ещё раз.';
const SERVER_TITLE_CODES = new Set([
  'movienight_link_unsupported',
  'movienight_title_not_found',
  'movienight_provider_unavailable',
  'movienight_catalog_disabled',
]);

type Outcome = { query: string; items: SearchItemDto[] } | { query: string; error: string };

export function AddScreen(): ReactElement {
  const navigate = useNavigate();
  const [params, setParams] = useSearchParams();
  const [value, setValue] = useState(() => params.get('q') ?? '');
  const [outcome, setOutcome] = useState<Outcome | null>(null);
  const requestId = useRef(0);
  const timer = useRef<ReturnType<typeof setTimeout> | null>(null);

  const fetchQuery = (query: string): void => {
    const id = ++requestId.current;
    movieNightApi.search(query).then(
      (r) => {
        if (id === requestId.current) setOutcome({ query, items: r.items });
      },
      (e: unknown) => {
        if (id !== requestId.current) return;
        const err = toApiError(e);
        setOutcome({ query, error: err && SERVER_TITLE_CODES.has(err.code) ? err.title : SEARCH_FAILED });
      },
    );
  };

  const clearTimer = (): void => {
    if (timer.current !== null) clearTimeout(timer.current);
    timer.current = null;
  };

  const invalidate = (): void => {
    requestId.current++;
  };

  const startSearch = (query: string): void => {
    setOutcome(null);
    fetchQuery(query);
  };

  // Открытие экрана с ?q= — поиск сразу; при размонтировании ответы игнорируются.
  useEffect(() => {
    const initial = (params.get('q') ?? '').trim();
    if (initial !== '') fetchQuery(initial);
    return () => {
      invalidate();
      clearTimer();
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  const onChange = (e: ChangeEvent<HTMLInputElement>): void => {
    const next = e.target.value;
    setValue(next);
    setParams(next === '' ? {} : { q: next }, { replace: true });
    clearTimer();
    requestId.current++;
    setOutcome(null);
    const query = next.trim();
    if (query !== '') {
      timer.current = setTimeout(() => {
        timer.current = null;
        startSearch(query);
      }, DEBOUNCE_MS);
    }
  };

  const onSubmit = (e: FormEvent): void => {
    e.preventDefault();
    clearTimer();
    const query = value.trim();
    if (query !== '') startSearch(query);
  };

  const current = value.trim();
  const shown = outcome !== null && outcome.query === current ? outcome : null;

  let body: ReactElement;
  if (current === '') {
    body = <p className="screen__text">{HINT}</p>;
  } else if (shown === null) {
    body = (
      <p className="screen__text" role="status">
        Ищем…
      </p>
    );
  } else if ('error' in shown) {
    body = (
      <p className="mn-error" role="alert">
        {shown.error}
      </p>
    );
  } else if (shown.items.length === 0) {
    body = <p className="screen__text">Ничего не найдено. Попробуйте другое название.</p>;
  } else {
    body = (
      <ul className="module-list">
        {shown.items.map((it) => (
          <li key={`${it.kind}-${it.externalId}`}>
            <button
              type="button"
              className="module-list__item mn-title-row"
              onClick={() =>
                void navigate(`/movienight/catalog/tmdb/${it.kind}/${encodeURIComponent(it.externalId)}`)
              }
            >
              <Poster file={it.posterFile} size="w154" alt={it.title} />
              <span className="mn-title-row__text">
                <span className="mn-row__title">{it.title}</span>
                <span className="mn-row__hint">
                  {kindYear(it.kind, it.year)}
                  {it.inCollection ? ' · в коллекции' : ''}
                </span>
              </span>
            </button>
          </li>
        ))}
      </ul>
    );
  }

  return (
    <main className="screen">
      <form className="mn-form" onSubmit={onSubmit}>
        <input
          className="mn-form__input"
          type="text"
          inputMode="search"
          enterKeyHint="search"
          autoFocus
          maxLength={200}
          placeholder="Название или ссылка TMDB / IMDb"
          aria-label="Название или ссылка TMDB / IMDb"
          value={value}
          onChange={onChange}
        />
      </form>
      {body}
      <p className="mn-attribution">
        Данные о фильмах — TMDB. This product uses the TMDB API but is not endorsed or certified by TMDB.
      </p>
    </main>
  );
}
