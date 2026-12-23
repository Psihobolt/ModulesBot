import { useState, type ReactElement } from 'react';
import { Navigate, useNavigate } from 'react-router';
import { ApiError } from '../../platform/api';
import { useWorkout } from './context';
import { normalizeExerciseName } from './format';
import { ErrorNote, MainAction, WorkoutScreen } from './ui';

export function ExerciseCatalog(): ReactElement {
  const { state, busy, run, refresh, onError } = useWorkout();
  const navigate = useNavigate();
  const [query, setQuery] = useState('');
  const [newName, setNewName] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [serverDuplicate, setServerDuplicate] = useState(false);
  const session = state.active;
  if (!session) return <Navigate to="/workout" replace />;
  const matches = state.exercises.filter((exercise) => normalizeExerciseName(exercise.name).includes(normalizeExerciseName(query)));
  const existing = newName !== null && normalizeExerciseName(newName)
    ? state.exercises.find((exercise) => normalizeExerciseName(newName) === normalizeExerciseName(exercise.name))
    : undefined;

  function open(id: string) {
    void navigate(`/workout/active/${id}`, { replace: true });
  }

  async function pick(exerciseId: string | null, name: string | null) {
    if (!session || busy) return;
    setError(null);
    if (exerciseId && session.entries.some((entry) => entry.exerciseId === exerciseId)) {
      open(exerciseId);
      return;
    }
    try {
      const updated = await run(exerciseId !== null
        ? { kind: 'pick', sessionId: session.id, exerciseId, name: null }
        : { kind: 'pick', sessionId: session.id, exerciseId: null, name: name! });
      if (!updated) return;
      const chosen = exerciseId ?? updated.exercises.find((exercise) =>
        normalizeExerciseName(exercise.name) === normalizeExerciseName(name!))?.id;
      if (chosen && updated.active?.entries.some((entry) => entry.exerciseId === chosen)) open(chosen);
    } catch (failure) {
      if (onError(failure)) return;
      if (failure instanceof ApiError && ['stale_state', 'exercise_exists'].includes(failure.code)) {
        try {
          await refresh();
          if (failure.code === 'exercise_exists') { setServerDuplicate(true); return; }
        } catch (error) { if (onError(error)) return; }
      }
      setError('Не удалось добавить упражнение. Попробуйте ещё раз.');
    }
  }

  if (newName !== null) {
    const trimmed = newName.trim();
    const create = () => {
      if (trimmed && !existing && !serverDuplicate && trimmed.length <= 120) void pick(null, trimmed);
    };
    return (
      <WorkoutScreen title="Новое упражнение">
        <section className="workout-panel workout-fields">
          <label htmlFor="workout-exercise-name">Название</label>
          <input id="workout-exercise-name" value={newName} maxLength={120} disabled={busy}
            onChange={(event) => { setNewName(event.currentTarget.value); setServerDuplicate(false); setError(null); }} />
          <small>Тип нагрузки · Вес и повторения</small>
          {serverDuplicate && !existing && <p role="status">Такое упражнение уже есть. Измените название или выберите его в справочнике.</p>}
          {existing && (
            <>
              <p role="status">Такое упражнение уже есть.</p>
              <button type="button" className="workout-button"
                onClick={() => void pick(existing.id, null)} disabled={busy}>Выбрать упражнение</button>
            </>
          )}
        </section>
        <ErrorNote error={error} />
        <MainAction text="Создать упражнение" action={create} disabled={!trimmed || !!existing || serverDuplicate || trimmed.length > 120}
          busy={busy} />
        <button type="button" className="workout-button" onClick={() => { setNewName(null); setError(null); }}
          disabled={busy}>Отмена</button>
      </WorkoutScreen>
    );
  }

  return (
    <WorkoutScreen title="Добавить упражнение">
      <div className="workout-fields">
        <label htmlFor="workout-search">Поиск по названию</label>
        <input id="workout-search" type="search" value={query} disabled={busy}
          onChange={(event) => setQuery(event.currentTarget.value)} />
      </div>
      {matches.length > 0 ? (
        <ul className="workout-rows workout-panel">
          {matches.map((exercise) => (
            <li key={exercise.id}>
              <button type="button" className="workout-row" disabled={busy}
                onClick={() => void pick(exercise.id, null)}>
                <span>
                  <strong>{exercise.name}</strong>
                  {session.entries.some((entry) => entry.exerciseId === exercise.id)
                    && <small>В тренировке</small>}
                </span>
                <span aria-hidden="true">›</span>
              </button>
            </li>
          ))}
        </ul>
      ) : <p className="screen__text">Упражнения не найдены.</p>}
      <ErrorNote error={error} />
      <button type="button" className="workout-button workout-button--primary" disabled={busy}
        onClick={() => { setNewName(query.trim().slice(0, 120)); setServerDuplicate(false); setError(null); }}>
        {query.trim() ? `Создать «${query.trim()}»` : 'Создать упражнение'}
      </button>
      <button type="button" className="workout-button" disabled={busy}
        onClick={() => void navigate(-1)}>К списку упражнений</button>
    </WorkoutScreen>
  );
}
