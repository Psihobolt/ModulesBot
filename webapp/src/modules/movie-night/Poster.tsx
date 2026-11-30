import { useEffect, useState, type ReactElement } from 'react';
import { movieNightApi, type PosterSize } from './api';

type Loaded = { size: PosterSize; file: string; url: string };

/** Постер через api.getBlob (с initData) и object URL; URL освобождается при смене файла и размонтировании. */
export function Poster(props: { file: string | null; size: PosterSize; alt: string }): ReactElement {
  const { file, size, alt } = props;
  const [loaded, setLoaded] = useState<Loaded | null>(null);

  useEffect(() => {
    if (file === null) return;
    let cancelled = false;
    let url: string | null = null;
    movieNightApi.poster(size, file).then(
      (blob) => {
        if (cancelled) return;
        url = URL.createObjectURL(blob);
        setLoaded({ size, file, url });
      },
      () => {
        // ошибка загрузки — остаётся плашка
      },
    );
    return () => {
      cancelled = true;
      if (url !== null) URL.revokeObjectURL(url);
    };
  }, [file, size]);

  const ready = loaded !== null && loaded.file === file && loaded.size === size ? loaded.url : null;
  return ready !== null ? (
    <img className={`mn-poster mn-poster--${size}`} src={ready} alt={alt} />
  ) : (
    <div className={`mn-poster mn-poster--${size} mn-poster--empty`} role="img" aria-label={alt}>
      {file === null ? 'Нет постера' : ''}
    </div>
  );
}
