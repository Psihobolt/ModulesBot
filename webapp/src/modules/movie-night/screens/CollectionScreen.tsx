import { useCallback, type ReactElement } from 'react';
import { useNavigate } from 'react-router';
import { useMainButton } from '../../../platform/buttons';
import { LoadErrorScreen, LoadingScreen } from '../../../platform/screens';
import { movieNightApi, type CollectionItemDto } from '../api';
import { kindYear } from '../format';
import { Poster } from '../Poster';
import { useLoad } from '../useLoad';

function CollectionView(props: { items: CollectionItemDto[] }): ReactElement {
  const navigate = useNavigate();
  useMainButton({ text: 'Добавить', onClick: () => void navigate('/movienight/collection/add') });
  return (
    <main className="screen">
      <h1 className="screen__title">Моя коллекция</h1>
      {props.items.length === 0 ? (
        <p className="screen__text">В коллекции пока пусто. Добавьте фильмы и сериалы, которые хотите посмотреть.</p>
      ) : (
        <ul className="module-list">
          {props.items.map((it) => (
            <li key={it.titleId}>
              <button
                type="button"
                className="module-list__item mn-title-row"
                onClick={() => void navigate(`/movienight/titles/${encodeURIComponent(it.titleId)}`)}
              >
                <Poster file={it.posterFile} size="w154" alt={it.title} />
                <span className="mn-title-row__text">
                  <span className="mn-row__title">{it.title}</span>
                  <span className="mn-row__hint">{kindYear(it.kind, it.year)}</span>
                </span>
              </button>
            </li>
          ))}
        </ul>
      )}
    </main>
  );
}

export function CollectionScreen(): ReactElement {
  const load = useCallback(() => movieNightApi.listCollection(), []);
  const { state, reload } = useLoad(load);
  if (state.status === 'loading') return <LoadingScreen />;
  if (state.status === 'error') return <LoadErrorScreen onRetry={reload} />;
  return <CollectionView items={state.data} />;
}
