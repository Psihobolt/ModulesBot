import { useLayoutEffect, useRef, useState, type ReactElement } from 'react';
import { Link, Navigate, useLocation, useNavigate } from 'react-router';
import { ApiError } from '../../platform/api';
import type { Session } from './api';
import { useWorkout } from './context';
import { resultText, sessionSets } from './format';
import { DeleteWorkoutConfirmation } from './Overview';
import { earliestEnd, localMinute, resolveEndMinute } from './time';
import { ErrorNote, MainAction, SessionStats, WorkoutScreen } from './ui';

export function ReviewWorkout(): ReactElement {
  const { state, review } = useWorkout();
  if (review && state.active?.id !== review.sessionId) {
    if (state.lastCompleted?.id === review.sessionId) return <Navigate to="/workout/finish/result" replace />;
    return <Navigate to="/workout" replace state={{ workoutNotice: 'Тренировка изменилась. Откройте актуальную запись.' }} />;
  }
  if (!state.active) return <Navigate to="/workout" replace />;
  return <Review key={state.active.id} session={state.active} />;
}

function Review({ session }: { session: Session }): ReactElement {
  const { busy, run, refresh, onError, review, setReview, reviewFocus, setReviewFocus } = useWorkout();
  const navigate = useNavigate();
  const [fallback] = useState(() => Date.now());
  const [previewAt, setPreviewAt] = useState(fallback);
  const attemptedEnd = useRef<number | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [timeError, setTimeError] = useState<string | null>(null);
  const [confirmDelete, setConfirmDelete] = useState(false);
  const currentReview = review?.sessionId === session.id
    ? review
    : { sessionId: session.id, proposed: fallback, edited: null };
  const lowerBound = earliestEnd(session);
  const proposed = currentReview.proposed;
  const fieldValue = currentReview.edited ?? localMinute(proposed, session.timeZone);
  function resolveEnd(now: number): number | null {
    return currentReview.edited === null ? proposed
      : resolveEndMinute(currentReview.edited, session.timeZone, proposed, lowerBound, now);
  }
  const sets = sessionSets(session);
  const empty = sets.length === 0;
  const missing = session.entries.filter((entry) => entry.sets.length === 0);

  useLayoutEffect(() => {
    if (!reviewFocus) return;
    const target = document.getElementById(`workout-review-${reviewFocus}`);
    target?.focus({ preventScroll: true });
    target?.scrollIntoView?.({ block: 'center' });
  }, [reviewFocus]);

  function openExercise(exerciseId: string, editId?: string) {
    setReview(currentReview);
    setReviewFocus(null);
    void navigate(`/workout/active/${exerciseId}`, { state: { source: 'review', editId } });
  }

  async function save(now: number) {
    if (busy || confirmDelete) return;
    const end = attemptedEnd.current ?? resolveEnd(now);
    if (end === null || end < lowerBound || end > now) {
      setTimeError('Укажите окончание после начала и последнего подхода, не позже текущего времени.');
      return;
    }
    if (attemptedEnd.current === null) {
      // A transport retry sends the same moment even when a later local-time offset has become available.
      attemptedEnd.current = end;
      setPreviewAt(now);
    }
    setError(null);
    setTimeError(null);
    try {
      const updated = await run({
        kind: 'finish', sessionId: session.id, confirmEmpty: empty, finishedAt: new Date(end).toISOString(),
      });
      if (updated && updated.lastCompleted?.id === session.id) {
        void navigate('/workout/finish/result', { replace: true });
      } else if (updated) {
        void navigate(`/workout/history/${session.id}`, { replace: true, state: { source: 'home' } });
      }
    } catch (failure) {
      if (onError(failure)) return;
      if (failure instanceof ApiError && failure.code === 'validation_error') {
        attemptedEnd.current = null;
        setTimeError('Сервер отклонил время окончания. Проверьте дату и время и попробуйте ещё раз.');
        return;
      }
      if (failure instanceof ApiError && failure.code === 'stale_state') {
        attemptedEnd.current = null;
        try {
          await refresh();
          setError('Тренировка изменилась. Проверьте запись и подтвердите её заново.');
          return;
        } catch (refreshError) { if (onError(refreshError)) return; }
      }
      setError('Не удалось подтвердить сохранение тренировки. Попробуйте ещё раз.');
    }
  }

  async function remove() {
    if (busy) return;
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
  }

  return (
    <WorkoutScreen title="Проверка тренировки">
      <SessionStats session={session} end={resolveEnd(previewAt)} />
      <section className="workout-panel workout-fields">
        <label htmlFor="workout-finish-time">Окончание тренировки</label>
        <input id="workout-finish-time" type="datetime-local" value={fieldValue} disabled={busy}
          aria-invalid={!!timeError} aria-describedby={timeError ? 'workout-finish-time-error' : undefined}
          onChange={(event) => {
            attemptedEnd.current = null;
            setPreviewAt(Date.now());
            setReview({ ...currentReview, edited: event.currentTarget.value });
            setTimeError(null);
          }} />
        {timeError && <p id="workout-finish-time-error" role="alert" className="workout-error">{timeError}</p>}
      </section>
      {missing.length > 0 && (
        <section className="workout-panel">
          <h2>Незавершённые упражнения</h2>
          <ul className="workout-rows">
            {missing.map((entry) => <li key={entry.exerciseId}>
              <button type="button" className="workout-row" onClick={() => openExercise(entry.exerciseId)} disabled={busy}>
                <span><strong>{entry.name}</strong><small>Без подходов</small></span><span aria-hidden="true">›</span>
              </button>
            </li>)}
          </ul>
        </section>
      )}
      {session.entries.map((entry) => (
        <section className="workout-panel" key={entry.exerciseId}>
          <h2>{entry.name}</h2>
          {!entry.sets.length ? <p>Без подходов</p> : (
            <ol className="workout-set-list">
              {entry.sets.map((set) => (
                <li key={set.id}>
                  <button type="button" id={`workout-review-${set.id}`} className="workout-button"
                    onClick={() => openExercise(entry.exerciseId, set.id)} disabled={busy}>{resultText(set)}</button>
                </li>
              ))}
            </ol>
          )}
        </section>
      ))}
      {empty && <p className="screen__text">Занятие без подходов можно сохранить как посещение.</p>}
      <ErrorNote error={error} />
      <MainAction text={empty ? 'Сохранить как посещение' : 'Сохранить тренировку'} action={() => void save(Date.now())}
        busy={busy} disabled={confirmDelete} />
      <button type="button" className="workout-button" onClick={() => void navigate(-1)} disabled={busy}>Вернуться к упражнениям</button>
      {empty && <button type="button" className="workout-button workout-button--danger" disabled={busy}
        onClick={() => setConfirmDelete(true)}>Удалить тренировку</button>}
      {confirmDelete && <DeleteWorkoutConfirmation onConfirm={() => void remove()} onCancel={() => setConfirmDelete(false)} />}
    </WorkoutScreen>
  );
}

export function WorkoutResult(): ReactElement {
  const { state } = useWorkout();
  const session = state.lastCompleted;
  const location = useLocation();

  if (!session?.finishedAt) return <Navigate to="/workout" replace />;
  return (
    <WorkoutScreen title="Тренировка завершена">
      <SessionStats session={session} end={Date.parse(session.finishedAt)} />
      <Link to={`/workout/history/${session.id}`} className="workout-button workout-button--primary"
        state={{ source: 'result', from: location.key }}>Открыть запись</Link>
      <Link to="/workout" replace className="workout-button">На главную дневника</Link>
    </WorkoutScreen>
  );
}
