import { useEffect, useLayoutEffect, useState, type ReactElement } from 'react';
import { Link, useLocation, useNavigate, useParams } from 'react-router';
import { LoadErrorScreen, LoadingScreen } from '../../platform/screens';
import type { Session } from './api';
import { useWorkout } from './context';
import { performedEntries, resultText } from './format';
import { HistoryNav } from './Overview';
import { HistoryRow, SessionStats, WorkoutScreen } from './ui';

function useHistoryData(enabled: boolean) {
  const { history, loadHistory, onError } = useWorkout();
  const [failed, setFailed] = useState(false);
  const [attempt, setAttempt] = useState(0);
  useEffect(() => {
    if (!enabled || history !== null) return;
    let active = true;
    void loadHistory().catch((error: unknown) => {
      if (active && !onError(error)) setFailed(true);
    });
    return () => { active = false; };
  }, [enabled, history, loadHistory, onError, attempt]);
  return {
    failed,
    retry() {
      setFailed(false);
      setAttempt((value) => value + 1);
    },
  };
}

function monthName(month: string): string {
  const date = new Date(`${month}-01T00:00:00Z`);
  const name = new Intl.DateTimeFormat('ru-RU', { month: 'long', timeZone: 'UTC' }).format(date);
  return `${name[0]?.toLocaleUpperCase('ru-RU') ?? ''}${name.slice(1)} ${month.slice(0, 4)}`;
}

function historyGroups(history: Session[], filter: string) {
  const months = new Map<string, Session[]>();
  const entries = history.slice().sort((a, b) => b.date.localeCompare(a.date)
    || Date.parse(b.startedAt) - Date.parse(a.startedAt));
  for (const session of entries) {
    if (filter && !performedEntries(session).some((entry) => entry.exerciseId === filter)) continue;
    const month = session.date.slice(0, 7);
    const group = months.get(month) ?? [];
    group.push(session);
    months.set(month, group);
  }
  return months;
}

export function HistoryScreen(): ReactElement {
  const { history, historyView, setHistoryView } = useWorkout();
  const navigate = useNavigate();
  const { failed, retry } = useHistoryData(true);
  useLayoutEffect(() => {
    if (history && historyView.scroll > 0) window.scrollTo(0, historyView.scroll);
  }, [history, historyView.scroll]);
  if (failed) return <LoadErrorScreen onRetry={retry} />;
  if (!history) return <LoadingScreen />;

  const filter = historyView.exerciseId;
  const performed = new Map(history.flatMap((session) =>
    performedEntries(session).map((entry) => [entry.exerciseId, entry.name] as const),
  ));
  const options = [...performed].sort((a, b) => a[1].localeCompare(b[1], 'ru-RU'));
  const groups = historyGroups(history, filter);

  function open(session: Session) {
    setHistoryView({ exerciseId: filter, scroll: window.scrollY });
    void navigate(`/workout/history/${session.id}`, { state: { source: 'history', exerciseId: filter || undefined } });
  }

  return (
    <WorkoutScreen title="История">
      <div className="workout-fields">
        <label htmlFor="workout-history-exercise">Упражнение</label>
        <select id="workout-history-exercise" value={filter}
          onChange={(event) => setHistoryView({ exerciseId: event.currentTarget.value, scroll: 0 })}>
          <option value="">Все упражнения</option>
          {options.map(([id, name]) => <option value={id} key={id}>{name}</option>)}
        </select>
      </div>
      {!groups.size && <p className="screen__text">{filter
        ? 'Тренировок с этим упражнением пока нет.'
        : 'Здесь появится первая завершённая тренировка.'}</p>}
      {[...groups].map(([month, sessions]) => (
        <section key={month} className="workout-panel">
          <h2>{monthName(month)}</h2>
          <ul className="workout-rows">
            {sessions.map((session) => <HistoryRow session={session} key={session.id} onSelect={() => open(session)} />)}
          </ul>
        </section>
      ))}
      <HistoryNav />
    </WorkoutScreen>
  );
}

type RecordLink = { source?: 'history' | 'home' | 'result'; exerciseId?: string };

export function WorkoutRecord(): ReactElement {
  const { state, history } = useWorkout();
  const { sessionId } = useParams();
  const navigate = useNavigate();
  const link = useLocation().state as RecordLink | null;
  const session = state.lastCompleted?.id === sessionId ? state.lastCompleted : history?.find((item) => item.id === sessionId);
  const { failed, retry } = useHistoryData(!session);
  const exerciseId = link?.exerciseId;

  useLayoutEffect(() => {
    if (!session) return;
    if (exerciseId) {
      const exercise = document.getElementById(`workout-record-${exerciseId}`);
      exercise?.focus({ preventScroll: true });
      exercise?.scrollIntoView?.({ block: 'start' });
    } else if (window.scrollY !== 0) {
      window.scrollTo(0, 0);
    }
  }, [exerciseId, session]);

  if (failed) return <LoadErrorScreen onRetry={retry} />;
  if (!session && !history) return <LoadingScreen />;
  if (!session?.finishedAt) return (
    <WorkoutScreen title="Тренировка не найдена">
      <Link to="/workout/history" replace className="workout-button">К истории</Link>
    </WorkoutScreen>
  );

  return (
    <WorkoutScreen title="Тренировка">
      <SessionStats session={session} end={Date.parse(session.finishedAt)} detailed />
      {!session.entries.length && <p className="screen__text">Упражнения не добавлены.</p>}
      {session.entries.map((entry) => (
        <section id={`workout-record-${entry.exerciseId}`} tabIndex={-1} className="workout-panel"
          key={entry.exerciseId}>
          <h2>{entry.name}</h2>
          {entry.sets.length > 0 ? <ol className="workout-set-list">
            {entry.sets.map((set) => <li key={set.id}>{resultText(set)}</li>)}
          </ol> : <p>Без подходов</p>}
        </section>
      ))}
      <Link to="/workout" replace className="workout-button workout-button--primary">На главную дневника</Link>
      {link?.source === 'history' && <button type="button" className="workout-button" onClick={() => void navigate(-1)}>К истории</button>}
      {link?.source === 'result' && <button type="button" className="workout-button" onClick={() => void navigate(-1)}>К итогу</button>}
    </WorkoutScreen>
  );
}
