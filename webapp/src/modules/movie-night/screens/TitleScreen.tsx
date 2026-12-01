import { useCallback, useRef, useState, type ReactElement } from 'react';
import { useNavigate, useParams } from 'react-router';
import { useMainButton } from '../../../platform/buttons';
import { LoadErrorScreen, LoadingScreen, MessageScreen } from '../../../platform/screens';
import { telegram } from '../../../platform/telegram';
import { movieNightApi, type TitleDto, type TitleKind } from '../api';
import { formatDate, formatRuntime, kindYear } from '../format';
import { pluralSeasons } from '../plural';
import { Poster } from '../Poster';
import { toApiError, useLoad } from '../useLoad';
import { ACTION_FAILED } from './common';

const COLLECTION = '/movienight/collection';

function ToCollectionScreen(props: { title: string }): ReactElement {
  const navigate = useNavigate();
  useMainButton({ text: 'К коллекции', onClick: () => void navigate(COLLECTION, { replace: true }) });
  return <MessageScreen title={props.title} />;
}

function RetryMessageScreen(props: { title: string; onRetry: () => void }): ReactElement {
  useMainButton({ text: 'Повторить', onClick: props.onRetry });
  return <MessageScreen title={props.title} />;
}

function TitleView(props: { data: TitleDto }): ReactElement {
  const { data } = props;
  const navigate = useNavigate();
  const [addedAt, setAddedAt] = useState<string | null>(data.addedAt);
  const [inCollection, setInCollection] = useState(data.inCollection);
  const [busy, setBusy] = useState(false);
  const [notice, setNotice] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);
  const lock = useRef(false);

  const fail = (e: unknown): void => {
    const err = toApiError(e);
    setError(err && (err.status === 409 || err.status === 404) ? err.title : ACTION_FAILED);
  };

  const add = async (): Promise<void> => {
    if (lock.current) return;
    lock.current = true;
    setBusy(true);
    setError(null);
    setNotice(null);
    try {
      const result = await movieNightApi.addToCollection(data.id);
      if (result.added) telegram.haptic.notification('success');
      setNotice(result.added ? 'Добавлено в коллекцию' : 'Уже в вашей коллекции');
      setAddedAt(result.item.addedAt);
      setInCollection(true);
    } catch (e) {
      fail(e);
    } finally {
      lock.current = false;
      setBusy(false);
    }
  };

  const remove = async (): Promise<void> => {
    if (lock.current) return;
    lock.current = true;
    setBusy(true);
    setError(null);
    setNotice(null);
    try {
      if (!(await telegram.showConfirm(`Удалить «${data.title}» из коллекции?`))) {
        lock.current = false;
        setBusy(false);
        return;
      }
      try {
        await movieNightApi.removeFromCollection(data.id);
      } catch (e) {
        if (toApiError(e)?.code !== 'movienight_entry_not_found') throw e;
      }
      void navigate(-1);
    } catch (e) {
      fail(e);
      lock.current = false;
      setBusy(false);
    }
  };

  useMainButton(inCollection ? null : { text: 'Добавить в коллекцию', loading: busy, onClick: () => void add() });

  const runtime =
    data.kind === 'movie'
      ? data.runtimeMinutes !== null && data.runtimeMinutes > 0
        ? formatRuntime(data.runtimeMinutes)
        : null
      : data.episodeRuntimeMinutes !== null && data.episodeRuntimeMinutes > 0
        ? `Серия ~${data.episodeRuntimeMinutes} мин`
        : null;

  return (
    <main className="screen">
      <div className="mn-card__poster">
        <Poster file={data.posterFile} size="w342" alt={data.title} />
      </div>
      <h1 className="screen__title">{data.title}</h1>
      {data.originalTitle !== null && data.originalTitle !== data.title && (
        <p className="screen__text">{data.originalTitle}</p>
      )}
      <p className="screen__text">{kindYear(data.kind, data.year)}</p>
      {data.genres.length > 0 && <p className="screen__text">{data.genres.join(', ')}</p>}
      {runtime !== null && <p className="screen__text">{runtime}</p>}
      {data.kind === 'series' && data.seasonCount !== null && data.seasonCount > 0 && (
        <p className="screen__text">{pluralSeasons(data.seasonCount)}</p>
      )}
      {data.overview !== null && <p className="mn-card__overview">{data.overview}</p>}
      <p className="mn-row__hint">Данные: TMDB</p>
      {notice && (
        <p className="notice" role="status">
          {notice}
        </p>
      )}
      {error && (
        <p className="mn-error" role="alert">
          {error}
        </p>
      )}
      {inCollection && (
        <section className="mn-actions">
          {addedAt !== null && <p className="screen__text">В вашей коллекции с {formatDate(addedAt)}</p>}
          <button type="button" className="mn-btn mn-btn--danger" disabled={busy} onClick={() => void remove()}>
            Удалить из коллекции
          </button>
        </section>
      )}
    </main>
  );
}

export function TitleScreen(): ReactElement {
  const { id, kind, tmdbId } = useParams();
  const validKind: TitleKind | null = kind === 'movie' || kind === 'series' ? kind : null;
  const invalid = id === undefined && (validKind === null || tmdbId === undefined);
  const load = useCallback(
    () =>
      id !== undefined
        ? movieNightApi.getTitle(id)
        : movieNightApi.getTmdbTitle(validKind ?? 'movie', tmdbId ?? ''),
    [id, validKind, tmdbId],
  );
  const { state, reload } = useLoad(load);

  if (invalid) return <ToCollectionScreen title="Тайтл не найден" />;
  if (state.status === 'loading') return <LoadingScreen />;
  if (state.status === 'error') {
    const err = state.error;
    if (err?.status === 404 && err.code === 'movienight_title_not_found') {
      return <ToCollectionScreen title="Тайтл не найден" />;
    }
    if (err && (err.status === 502 || err.status === 503)) {
      return <RetryMessageScreen title={err.title} onRetry={reload} />;
    }
    return <LoadErrorScreen onRetry={reload} />;
  }
  return <TitleView key={state.data.id} data={state.data} />;
}
