import { useRef, useState, type ReactElement } from 'react';
import { Navigate, useBlocker, useLocation, useNavigate, useParams } from 'react-router';
import { ApiError } from '../../platform/api';
import type { Entry, Exercise, Session, SetDto, SetInput } from './api';
import { useWorkout } from './context';
import { allowedSteps, formatDate, kilograms, parseReps, parseWeight, resultText, suggestion, weightField } from './format';
import { Confirmation, ErrorNote, MainAction, WorkoutScreen } from './ui';

type EntryRoute = { source?: 'review'; editId?: string };
type Draft = {
  saved: SetDto | null;
  initial: SetInput | undefined;
  weight: string;
  reps: string;
};

function makeDraft(exercise: Exercise, entry: Entry, saved?: SetDto): Draft {
  const suggested = saved ?? suggestion(exercise, entry);
  return {
    saved: saved ?? null, initial: suggested, weight: suggested ? weightField(suggested.weightGrams) : '',
    reps: suggested ? String(suggested.reps) : '',
  };
}

function isChanged(draft: Draft): boolean {
  if (!draft.weight.trim() && !draft.reps.trim()) return false;
  return parseWeight(draft.weight) !== (draft.initial?.weightGrams ?? null)
    || parseReps(draft.reps) !== (draft.initial?.reps ?? null)
    || (!!draft.weight.trim() && parseWeight(draft.weight) === null)
    || (!!draft.reps.trim() && parseReps(draft.reps) === null);
}

function NumberInput({ id, label, value, onChange, onStep, decimal, disabled }: {
  id: string; label: string; value: string; onChange: (value: string) => void;
  onStep: (sign: number) => void; decimal?: boolean; disabled: boolean;
}): ReactElement {
  return (
    <div className="workout-fields">
      <label htmlFor={id}>{label}</label>
      <div className="workout-number">
        <button type="button" className="workout-button" aria-label={`Уменьшить: ${label}`}
          onClick={() => onStep(-1)} disabled={disabled}>−</button>
        <input id={id} type="text" inputMode={decimal ? 'decimal' : 'numeric'} value={value}
          onChange={(event) => onChange(event.currentTarget.value)} disabled={disabled} />
        <button type="button" className="workout-button" aria-label={`Увеличить: ${label}`}
          onClick={() => onStep(1)} disabled={disabled}>+</button>
      </div>
    </div>
  );
}

export function ExerciseScreen(): ReactElement {
  const { exerciseId } = useParams();
  const { state } = useWorkout();
  const source = useLocation().state as EntryRoute | null;
  const [openedSessionId] = useState(state.active?.id);
  if (!state.active || state.active.id !== openedSessionId) {
    return <Navigate to="/workout" replace state={openedSessionId
      ? { workoutNotice: 'Тренировка изменилась. Этот подход сохранить нельзя.' }
      : undefined} />;
  }
  const exercise = state.exercises.find((item) => item.id === exerciseId);
  const entry = state.active.entries.find((item) => item.exerciseId === exerciseId);
  if (!exercise || !entry) return <Navigate to="/workout/active" replace />;
  return <Editor key={`${state.active.id}:${exercise.id}:${source?.editId ?? ''}`}
    exercise={exercise} entry={entry} session={state.active} source={source} />;
}

function Editor({ exercise, entry, session, source }: {
  exercise: Exercise; entry: Entry; session: Session; source: EntryRoute | null;
}): ReactElement {
  const { busy, run, refresh, onError, setReviewFocus } = useWorkout();
  const navigate = useNavigate();
  const [draft, setDraft] = useState(() => makeDraft(exercise, entry,
    entry.sets.find((set) => set.id === source?.editId)));
  const [saveError, setSaveError] = useState<string | null>(null);
  const [retry, setRetry] = useState(false);
  const [conflict, setConflict] = useState<SetDto | null>(null);
  const [nextSet, setNextSet] = useState<SetDto | null>(null);
  const [confirmDelete, setConfirmDelete] = useState(false);
  const [saving, setSaving] = useState(false);
  const savingRef = useRef(false);
  const allowNavigation = useRef(false);
  const changed = isChanged(draft);
  const blocker = useBlocker(({ currentLocation, nextLocation }) =>
    !allowNavigation.current && changed && currentLocation.key !== nextLocation.key,
  );
  const inputBusy = busy || saving;
  const fromReview = source?.source === 'review';

  function returnToReview(id: string) {
    setReviewFocus(id);
    allowNavigation.current = true;
    void navigate(-1);
  }

  function showInput(weight: string, reps: string) {
    setDraft({ ...draft, weight, reps });
    setSaveError(null);
    setRetry(false);
  }

  function chooseSet(set: SetDto) {
    if (busy) return;
    if (changed) {
      setNextSet(set);
      return;
    }
    openSet(set);
  }

  function openSet(set: SetDto) {
    setDraft(makeDraft(exercise, entry, set));
    setRetry(false);
    setSaveError(null);
    setNextSet(null);
  }

  async function save() {
    if (savingRef.current || busy || conflict || confirmDelete || blocker.state === 'blocked' || nextSet) return;
    const weightGrams = parseWeight(draft.weight);
    const reps = parseReps(draft.reps);
    if (weightGrams === null || reps === null) {
      setSaveError('Введите положительный вес и целое число повторений.');
      return;
    }
    savingRef.current = true;
    setSaving(true);
    setSaveError(null);
    try {
      const updated = await run(draft.saved
        ? { kind: 'editSet', sessionId: session.id, setId: draft.saved.id, weightGrams, reps }
        : { kind: 'addSet', sessionId: session.id, exerciseId: exercise.id, weightGrams, reps }, retry);
      if (!updated) return;
      setRetry(false);
      if (fromReview && draft.saved) {
        returnToReview(draft.saved.id);
        return;
      }
      const updatedEntry = updated.active?.entries.find((item) => item.exerciseId === exercise.id);
      if (updatedEntry) {
        setDraft(makeDraft(updated.exercises.find((item) => item.id === exercise.id) ?? exercise, updatedEntry));
      }
    } catch (failure) {
      if (onError(failure)) return;
      if (failure instanceof ApiError && ['stale_state', 'not_found'].includes(failure.code)) {
        try {
          const updated = await refresh();
          const currentEntry = updated.active?.id === session.id
            ? updated.active.entries.find((item) => item.exerciseId === exercise.id) : undefined;
          if (!currentEntry) return;
          if (draft.saved) {
            const recorded = currentEntry.sets.find((set) => set.id === draft.saved?.id);
            if (!recorded) {
              setDraft(makeDraft(exercise, currentEntry));
              setRetry(false);
              setSaveError('Этот подход удалён. Правку сохранить нельзя.');
              return;
            }
            if (recorded.weightGrams !== draft.saved.weightGrams || recorded.reps !== draft.saved.reps) {
              setConflict(recorded);
              setRetry(false);
              return;
            }
          }
          setRetry(false);
          setSaveError('Тренировка изменилась. Проверьте ввод и подтвердите подход ещё раз.');
          return;
        } catch (refreshError) {
          if (onError(refreshError)) return;
        }
      }
      setRetry(true);
      setSaveError('Не удалось подтвердить сохранение. Попробуйте ещё раз.');
    } finally {
      savingRef.current = false;
      setSaving(false);
    }
  }

  async function updateStep(stepGrams: number) {
    if (inputBusy || stepGrams === exercise.stepGrams) return;
    try {
      await run({ kind: 'step', exerciseId: exercise.id, stepGrams });
    } catch (failure) {
      if (onError(failure)) return;
      if (failure instanceof ApiError && failure.code === 'stale_state') {
        try { await refresh(); } catch (error) { if (onError(error)) return; }
      }
      setSaveError('Не удалось сохранить шаг веса. Попробуйте ещё раз.');
    }
  }

  async function remove() {
    if (!draft.saved || inputBusy) return;
    const { id } = draft.saved;
    setConfirmDelete(false);
    try {
      const updated = await run({ kind: 'removeSet', sessionId: session.id, setId: id });
      if (!updated) return;
      if (fromReview) {
        returnToReview(id);
        return;
      }
      const currentEntry = updated.active?.entries.find((item) => item.exerciseId === exercise.id);
      if (currentEntry) setDraft(makeDraft(exercise, currentEntry));
      setSaveError(null);
      setRetry(false);
    } catch (failure) {
      if (onError(failure)) return;
      if (failure instanceof ApiError && failure.code === 'stale_state') {
        try { await refresh(); } catch (error) { if (onError(error)) return; }
      }
      setSaveError('Не удалось удалить подход. Проверьте актуальную запись и попробуйте ещё раз.');
    }
  }

  function resolveConflict(accept: boolean) {
    if (!conflict) return;
    setConflict(null);
    if (accept && fromReview) {
      returnToReview(conflict.id);
    } else if (accept) {
      setDraft(makeDraft(exercise, entry));
    } else {
      setDraft({ ...draft, initial: conflict, saved: conflict });
    }
  }

  const number = draft.saved ? entry.sets.findIndex((set) => set.id === draft.saved?.id) + 1 : entry.sets.length + 1;
  if (conflict) {
    const input = { weightGrams: parseWeight(draft.weight)!, reps: parseReps(draft.reps)! };
    return (
      <WorkoutScreen title="Подход изменился">
        <p>{exercise.name} · Подход № {number}</p>
        <p>Этот подход уже изменили в другом окне.</p>
        <dl className="workout-conflict">
          <div><dt>Сейчас в дневнике</dt><dd>{resultText(conflict)}</dd></div>
          <div><dt>Твой ввод</dt><dd>{resultText(input)}</dd></div>
        </dl>
        <MainAction text="Принять актуальный подход" action={() => resolveConflict(true)} />
        <button type="button" className="workout-button" onClick={() => resolveConflict(false)}>
          Вернуться к своему вводу
        </button>
        {blocker.state === 'blocked' && <Confirmation title="Выйти без сохранения?" confirm="Выйти без сохранения"
          onConfirm={() => blocker.proceed()} onCancel={() => blocker.reset()} />}
      </WorkoutScreen>
    );
  }

  const index = session.entries.findIndex((item) => item.exerciseId === exercise.id);
  const previous = session.entries[index - 1];
  const next = session.entries[index + 1];
  const rows = Math.max(exercise.previousSets.length, entry.sets.length, number);
  const submitLabel = retry ? 'Повторить' : draft.saved ? 'Сохранить правку' : 'Подтвердить подход';
  const askDiscard = blocker.state === 'blocked' || nextSet !== null;
  return (
    <WorkoutScreen title={exercise.name}>
      {!fromReview && (previous || next) && (
        <div className="workout-switcher">
          <button type="button" className="workout-button" aria-label="Предыдущее упражнение"
            onClick={() => void navigate(`/workout/active/${previous?.exerciseId}`, { replace: true })}
            disabled={!previous || inputBusy}>‹</button>
          <small>Упражнение {index + 1} из {session.entries.length}</small>
          <button type="button" className="workout-button" aria-label="Следующее упражнение"
            onClick={() => void navigate(`/workout/active/${next?.exerciseId}`, { replace: true })}
            disabled={!next || inputBusy}>›</button>
        </div>
      )}
      {!fromReview && (
        <section className="workout-panel">
          <h2>Подходы</h2>
          <small>{exercise.previousDate ? `Прошлая тренировка · ${formatDate(exercise.previousDate)}` : 'Первое выполнение'}</small>
          <table className="workout-table">
            <thead><tr><th scope="col">№</th><th scope="col">В прошлый раз</th><th scope="col">Сегодня</th></tr></thead>
            <tbody>{Array.from({ length: rows }, (_, i) => {
              const set = entry.sets[i];
              return <tr key={set?.id ?? i}>
                <th scope="row">{i + 1}</th><td>{resultText(exercise.previousSets[i])}</td>
                <td>{set ? <button type="button" disabled={inputBusy} onClick={() => chooseSet(set)}>{resultText(set)}</button>
                  : i + 1 === number ? 'Ввод' : '—'}</td>
              </tr>;
            })}</tbody>
          </table>
        </section>
      )}
      <section className="workout-panel workout-fields">
        <h2>{draft.saved ? 'Правка подхода' : 'Новый подход'} № {Math.max(number, 1)}</h2>
        <NumberInput id="workout-weight" label="Вес, кг" value={draft.weight} decimal disabled={inputBusy}
          onChange={(value) => showInput(value, draft.reps)}
          onStep={(sign) => {
            const grams = Math.max(1, Math.min(2147483647, (parseWeight(draft.weight) ?? 0) + sign * exercise.stepGrams));
            showInput(weightField(grams), draft.reps);
          }} />
        <div className="workout-steps" aria-label="Шаг, кг" role="group">
          <small>Шаг, кг</small>
          {allowedSteps.map((step) => <button key={step} type="button" className="workout-button"
            aria-pressed={exercise.stepGrams === step} onClick={() => void updateStep(step)}
            disabled={inputBusy}>{kilograms(step)}</button>)}
        </div>
        <NumberInput id="workout-reps" label="Повторения" value={draft.reps} disabled={inputBusy}
          onChange={(value) => showInput(draft.weight, value)}
          onStep={(sign) => showInput(draft.weight, String(Math.max(1, Math.min(2147483647, (parseReps(draft.reps) ?? 0) + sign))))} />
      </section>
      <ErrorNote error={saveError} />
      <MainAction text={submitLabel} action={() => void save()} busy={inputBusy} disabled={askDiscard || confirmDelete} />
      <button type="button" className="workout-button" disabled={inputBusy} onClick={() => void navigate(-1)}>
        {fromReview ? 'Отмена' : 'К списку упражнений'}
      </button>
      {draft.saved && <button type="button" className="workout-button workout-button--danger" disabled={inputBusy}
        onClick={() => setConfirmDelete(true)}>Удалить подход</button>}
      {confirmDelete && <Confirmation title="Удалить выбранный подход?" confirm="Удалить" cancelLabel="Отмена"
        onConfirm={() => void remove()} onCancel={() => setConfirmDelete(false)} />}
      {askDiscard && <Confirmation title="Выйти без сохранения?" confirm="Выйти без сохранения"
        onConfirm={() => {
          if (blocker.state === 'blocked') blocker.proceed();
          else if (nextSet) openSet(nextSet);
        }}
        onCancel={() => {
          if (blocker.state === 'blocked') blocker.reset();
          setNextSet(null);
        }} />}
    </WorkoutScreen>
  );
}
