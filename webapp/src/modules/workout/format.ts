import type { Entry, Exercise, Session, SetInput } from './api';

export const sessionTitle = 'Свободная тренировка';
export const allowedSteps = [100, 250, 500, 1000, 2500, 5000, 10000];

export function word(n: number, forms: [string, string, string]): string {
  const end = n % 10;
  const tens = n % 100;
  if (tens >= 11 && tens <= 14) return forms[2];
  return end === 1 ? forms[0] : end >= 2 && end <= 4 ? forms[1] : forms[2];
}

export function kilograms(grams: number): string {
  return new Intl.NumberFormat('ru-RU', { maximumFractionDigits: 3 }).format(grams / 1000);
}

export function weightField(grams: number): string {
  return String(grams / 1000).replace('.', ',');
}

export function parseWeight(value: string): number | null {
  const text = value.trim();
  if (!/^(?:\d+(?:[.,]\d{0,3})?|[.,]\d{1,3})$/.test(text)) return null;
  const grams = Math.round(Number(text.replace(',', '.')) * 1000);
  return grams > 0 && grams <= 2147483647 ? grams : null;
}

export function parseReps(value: string): number | null {
  const text = value.trim();
  if (!/^\d+$/.test(text)) return null;
  const reps = Number(text);
  return reps > 0 && reps <= 2147483647 ? reps : null;
}

export function resultText(set?: SetInput): string {
  return set ? `${kilograms(set.weightGrams)} кг × ${set.reps}` : '—';
}

export function formatDate(date: string): string {
  return date.split('-').reverse().join('.');
}

export function performedEntries(session: Session): Entry[] {
  return session.entries.filter((entry) => entry.sets.length > 0);
}

export function sessionExercises(session: Session): string {
  const entries = performedEntries(session);
  if (!entries.length) return 'Посещение без подходов';
  const names = entries.slice(0, 3).map((entry) => entry.name).join(' · ');
  return entries.length > 3 ? `${names} · ещё ${entries.length - 3}` : names;
}

export function sessionSets(session: Session) {
  return session.entries.flatMap((entry) => entry.sets);
}

export function workoutVolume(session: Session): number {
  return sessionSets(session).reduce((total, set) => total + set.weightGrams * set.reps, 0);
}

export function duration(start: number, end: number): string {
  const seconds = Math.max(0, Math.floor((end - start) / 1000));
  const minutes = Math.floor(seconds / 60);
  const component = String(seconds % 60).padStart(2, '0');
  if (minutes < 60) return `${minutes}:${component}`;
  return `${Math.floor(minutes / 60)}:${String(minutes % 60).padStart(2, '0')}:${component}`;
}

export function normalizeExerciseName(value: string): string {
  // Сопоставляем регистр по отдельным символам, как ключ ToUpperInvariant на сервере.
  return Array.from(value.trim(), (character) => {
    const upper = character.toUpperCase();
    return Array.from(upper).length === 1 ? upper : character;
  }).join('');
}

export function suggestion(exercise: Exercise, entry: Entry): SetInput | undefined {
  return exercise.previousSets[entry.sets.length] ?? entry.sets.at(-1);
}
