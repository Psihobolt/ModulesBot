import { useEffect, useRef, type ReactElement, type ReactNode } from 'react';
import { Link } from 'react-router';
import { useMainButton } from '../../platform/buttons';
import { duration, formatDate, kilograms, performedEntries, sessionExercises, sessionSets, sessionTitle, workoutVolume } from './format';
import { localMinute } from './time';
import type { Session } from './api';

export function WorkoutScreen({ title, children }: { title: string; children: ReactNode }): ReactElement {
  return (
    <main className="screen workout">
      <h1 className="screen__title">{title}</h1>
      {children}
    </main>
  );
}

export function MainAction({ text, action, disabled, busy }: {
  text: string; action: () => void; disabled?: boolean; busy?: boolean;
}): ReactElement {
  useMainButton({ text, onClick: action, enabled: !disabled && !busy, loading: busy });
  return (
    <button type="button" className="workout-button workout-button--primary"
      disabled={disabled || busy} onClick={action}>
      {text}
    </button>
  );
}

export function ErrorNote({ error }: { error: string | null }): ReactElement | null {
  return error ? <p role="alert" className="workout-error">{error}</p> : null;
}

export function Confirmation({ title, confirm, onConfirm, onCancel, children, cancelLabel = 'Остаться' }: {
  title: string;
  confirm: string;
  onConfirm: () => void;
  onCancel: () => void;
  children?: ReactNode;
  cancelLabel?: string;
}): ReactElement {
  const dialog = useRef<HTMLDialogElement>(null);
  const cancel = useRef<HTMLButtonElement>(null);
  useEffect(() => {
    const node = dialog.current;
    if (node && typeof node.showModal === 'function') {
      node.showModal();
      return () => node.close();
    }
    if (node) node.open = true;
    cancel.current?.focus();
  }, []);
  return (
    <dialog ref={dialog} className="workout-dialog" aria-label={title} onCancel={(event) => {
      event.preventDefault();
      onCancel();
    }}>
      <h2>{title}</h2>
      {children}
      <div className="workout-actions">
        <button ref={cancel} type="button" className="workout-button" onClick={onCancel}>{cancelLabel}</button>
        <button type="button" className="workout-button workout-button--danger" onClick={onConfirm}>{confirm}</button>
      </div>
    </dialog>
  );
}

export function SessionStats({ session, end, detailed }: {
  session: Session; end: number | null; detailed?: boolean;
}): ReactElement {
  const sets = sessionSets(session).length;
  const exercises = performedEntries(session).length;
  const start = Date.parse(session.startedAt);
  const from = detailed ? localMinute(start, session.timeZone) : null;
  const to = detailed && end !== null ? localMinute(end, session.timeZone) : null;
  const endDate = to && from && from.slice(0, 10) !== to.slice(0, 10) ? to.slice(0, 10) : null;
  return (
    <section className="workout-panel" aria-label="Сведения о тренировке">
      <p className="workout-date">{formatDate(session.date)}</p>
      <h2>{sessionTitle}</h2>
      {from && to && (
        <dl className="workout-times">
          <div>
            <dt>Начало</dt>
            <dd><time dateTime={session.startedAt}>{from.slice(11)}</time></dd>
          </div>
          <div>
            <dt>Окончание</dt>
            <dd>
              <time dateTime={session.finishedAt ?? undefined}>{to.slice(11)}</time>
              {endDate && <small>{formatDate(endDate)}</small>}
            </dd>
          </div>
        </dl>
      )}
      <p className="workout-stat">
        Упражнения · {exercises}{detailed && ` из ${session.entries.length}`}<br />
        Подходы · {sets}<br />
        {sets > 0 && <>Общий объём · {kilograms(workoutVolume(session))} кг<br /></>}
        Время занятия · {end !== null ? duration(start, end) : '—'}
      </p>
    </section>
  );
}

export function HistoryRow({ session, onSelect }: { session: Session; onSelect: () => void }): ReactElement {
  return (
    <li>
      <button type="button" className="workout-row" onClick={onSelect}>
        <span>
          <strong>{formatDate(session.date)} · {sessionTitle}</strong>
          <small>{sessionExercises(session)}</small>
        </span>
        <span aria-hidden="true">›</span>
      </button>
    </li>
  );
}

export function WorkoutNav({ current, label, action, busy }: {
  current?: 'home' | 'history'; label: string; action: () => void; busy?: boolean;
}): ReactElement {
  return (
    <nav className="workout-nav" aria-label="Разделы дневника">
      <Link to="/workout" aria-current={current === 'home' ? 'page' : undefined}
        onClick={current === 'home' ? (event) => { event.preventDefault(); window.scrollTo(0, 0); } : undefined}>
        Главная
      </Link>
      <button type="button" className="workout-button workout-button--primary"
        disabled={busy} onClick={action}>{label}</button>
      <Link to="/workout/history" aria-current={current === 'history' ? 'page' : undefined}
        onClick={current === 'history' ? (event) => { event.preventDefault(); window.scrollTo(0, 0); } : undefined}>
        Прогресс
      </Link>
    </nav>
  );
}
