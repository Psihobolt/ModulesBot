import { useState, type ReactElement } from 'react';
import { Link, Navigate, useLocation, useNavigate } from 'react-router';
import { ApiError } from '../../platform/api';
import { useWorkout } from './context';
import { formatDate, sessionSets, sessionTitle, word } from './format';
import { currentTimeZone } from './time';
import { Confirmation, ErrorNote, HistoryRow, MainAction, WorkoutNav, WorkoutScreen } from './ui';

function useStartWorkout() {
  const { state, run, refresh, onError } = useWorkout();
  const navigate = useNavigate();
  const [error, setError] = useState<string | null>(null);

  async function start() {
    if (state.active) {
      void navigate('/workout/active');
      return;
    }
    setError(null);
    try {
      const result = await run({ kind: 'start', timeZone: currentTimeZone() });
      if (result?.active) void navigate('/workout/active');
    } catch (failure) {
      if (onError(failure)) return;
      if (failure instanceof ApiError && ['active_exists', 'stale_state'].includes(failure.code)) {
        try {
          const updated = await refresh();
          setError(updated.active ? null : 'Дневник обновился. Попробуйте ещё раз.');
          return;
        } catch (reloadFailure) {
          if (onError(reloadFailure)) return;
        }
      }
      setError('Не удалось начать тренировку. Попробуйте ещё раз.');
    }
  }

  return { start: () => { void start(); }, error };
}

export function HistoryNav(): ReactElement {
  const { state, busy } = useWorkout();
  const { start, error } = useStartWorkout();
  return (
    <>
      <ErrorNote error={error} />
      <WorkoutNav current="history" label={state.active ? 'Продолжить' : 'Старт'} action={start} busy={busy} />
    </>
  );
}

export function WorkoutHome(): ReactElement {
  const { state, busy, history } = useWorkout();
  const navigate = useNavigate();
  const { start, error } = useStartWorkout();
  const notice = (useLocation().state as { workoutNotice?: string } | null)?.workoutNotice;
  const recent = history?.slice(0, 3) ?? (state.lastCompleted ? [state.lastCompleted] : []);
  const label = state.active ? 'Продолжить тренировку' : 'Начать тренировку';

  return (
    <WorkoutScreen title="Дневник тренировок">
      <Link to="/" className="workout-link">Все приложения</Link>
      <ErrorNote error={notice ?? null} />
      {state.active && (
        <section className="workout-hero">
          <small>Тренировка идёт</small>
          <h2>{sessionTitle}</h2>
          <p>Подходы · {sessionSets(state.active).length}</p>
        </section>
      )}
      <ErrorNote error={error} />
      <MainAction text={label} action={start} busy={busy} />
      <section className="workout-panel">
        <h2>Последние тренировки</h2>
        {recent.length > 0 ? (
          <ul className="workout-rows">
            {recent.map((session) => <HistoryRow key={session.id} session={session}
              onSelect={() => void navigate(`/workout/history/${session.id}`, { state: { source: 'home' } })} />)}
          </ul>
        ) : <p>Здесь появится первая завершённая тренировка.</p>}
        <Link className="workout-link" to="/workout/history">Вся история</Link>
      </section>
      <WorkoutNav current="home" label={state.active ? 'Продолжить' : 'Старт'} action={start} busy={busy} />
    </WorkoutScreen>
  );
}

export function ActiveWorkout(): ReactElement {
  const { state, busy, setReview, setReviewFocus, run, onError, refresh } = useWorkout();
  const navigate = useNavigate();
  const [error, setError] = useState<string | null>(null);
  const [confirmDelete, setConfirmDelete] = useState(false);
  const session = state.active;
  if (!session) return <Navigate to="/workout" replace />;

  const count = sessionSets(session).length;
  const remove = async () => {
    setConfirmDelete(false);
    try {
      if (await run({ kind: 'removeSession', sessionId: session.id })) {
        void navigate('/workout', { replace: true });
      }
    } catch (failure) {
      if (onError(failure)) return;
      if (failure instanceof ApiError && ['stale_state', 'session_not_empty'].includes(failure.code)) {
        try { await refresh(); } catch (error) { if (onError(error)) return; }
      }
      setError('Не удалось удалить тренировку. Проверьте её состояние и попробуйте ещё раз.');
    }
  };

  function finish() {
    if (!session || busy) return;
    setReview({ sessionId: session.id, proposed: Date.now(), edited: null });
    setReviewFocus(null);
    void navigate('/workout/finish');
  }

  function add() {
    if (!busy) void navigate('/workout/active/catalog');
  }

  return (
    <WorkoutScreen title={sessionTitle}>
      <section className="workout-hero">
        <small>{formatDate(session.date)}</small>
        <h2>Тренировка идёт</h2>
        <p>Подходы · {count}</p>
      </section>
      <section className="workout-panel">
        <h2>Упражнения</h2>
        {session.entries.length ? (
          <ul className="workout-rows">
            {session.entries.map((entry) => (
              <li key={entry.exerciseId}>
                <Link className="workout-row" to={`/workout/active/${entry.exerciseId}`}>
                  <span>
                    <strong>{entry.name}</strong>
                    <small>{entry.sets.length > 0
                      ? `${entry.sets.length} ${word(entry.sets.length, ['подход', 'подхода', 'подходов'])}`
                      : 'Без подходов'}</small>
                  </span>
                  <span aria-hidden="true">›</span>
                </Link>
              </li>
            ))}
          </ul>
        ) : <p>Выберите первое упражнение.</p>}
        <button type="button" className="workout-button" onClick={add} disabled={busy}>Добавить упражнение</button>
      </section>
      <ErrorNote error={error} />
      <MainAction text="Завершить тренировку" action={finish} busy={busy} disabled={confirmDelete} />
      {count === 0 && (
        <button type="button" className="workout-button workout-button--danger" disabled={busy}
          onClick={() => setConfirmDelete(true)}>Удалить тренировку</button>
      )}
      {confirmDelete && <DeleteWorkoutConfirmation onCancel={() => setConfirmDelete(false)} onConfirm={() => void remove()} />}
      <WorkoutNav label="Упражнение" action={add} busy={busy} />
    </WorkoutScreen>
  );
}

export function DeleteWorkoutConfirmation({ onCancel, onConfirm }: {
  onCancel: () => void; onConfirm: () => void;
}): ReactElement {
  return (
    <Confirmation title="Удалить тренировку без сохранения в историю?" cancelLabel="Отмена"
      confirm="Удалить" onConfirm={onConfirm} onCancel={onCancel} />
  );
}
