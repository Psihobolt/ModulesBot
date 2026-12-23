import { fireEvent, render, screen } from '@testing-library/react';
import { vi } from 'vitest';
import { App } from '../../../App';
import { modules } from '../../index';
import { ME, jsonResponse, problemResponse, stubFetch } from '../../../platform/__tests__/testUtils';
import type { Entry, Exercise, Session, SetDto, State } from '../api';

export const PRESS = 'Жим штанги лёжа';
export const SQUAT = 'Приседания со штангой';
export const SESSION_ID = 'e65c28df-1d9a-45b0-a740-923d74952385';
export const PRESS_ID = 'df17bac0-bb32-46bb-8ca1-9853ece453a0';
export const SQUAT_ID = '96a1bbb3-4097-47a3-b739-9c3d5775ab99';
export const SET_ID = 'fd0bde7f-442f-49ac-b394-33b9c9b0a96d';
export const SESSION_STARTED_AT = '2026-12-20T20:50:00Z';
export const SET_PERFORMED_AT = '2026-12-20T20:55:21Z';

export const press: Exercise = {
  id: PRESS_ID, name: PRESS, personal: false, stepGrams: 2500, previousDate: null, previousSets: [],
};
export const squat: Exercise = { ...press, id: SQUAT_ID, name: SQUAT };

export function set(override: Partial<SetDto> = {}): SetDto {
  return { id: SET_ID, weightGrams: 60000, reps: 10, performedAt: SET_PERFORMED_AT, ...override };
}

export function entry(exercise: Exercise, sets: SetDto[] = []): Entry {
  return { exerciseId: exercise.id, name: exercise.name, sets };
}

export function session(overrides: Partial<Session> = {}): Session {
  return {
    id: SESSION_ID, date: '2026-12-20', timeZone: 'Europe/Moscow',
    startedAt: SESSION_STARTED_AT, finishedAt: null, entries: [],
    ...overrides,
  };
}

export function state(overrides: Partial<State> = {}): State {
  return { version: 0, exercises: [press, squat], active: null, completedCount: 0, lastCompleted: null, ...overrides };
}

type Call = { method: string; path: string; body: Record<string, unknown> | undefined };
type Handler = (call: Call) => Response | Promise<Response>;
type Responses = Record<string, Handler>;

export function fakeApi(routes: Responses, available: string[] | null = ['movienight', 'workout']) {
  const calls: Call[] = [];
  stubFetch((url, init) => {
    const method = init?.method ?? 'GET';
    const path = url.replace(/^\/api/, '');
    const body = typeof init?.body === 'string' ? JSON.parse(init.body) as Record<string, unknown> : undefined;
    const call = { method, path, body };
    calls.push(call);
    const handler = routes[`${method} ${path}`];
    if (handler) return handler(call);
    if (method === 'GET' && path === '/platform/me') {
      return jsonResponse({ ...ME, ...(available === null ? {} : { availableModules: available }) });
    }
    if (method === 'GET' && path === '/movienight/groups') return jsonResponse([]);
    return problemResponse(500, 'unhandled', { path, method });
  });
  return { requests: (method: string, path: string) => calls.filter((call) => call.method === method && call.path === path) };
}

export function renderApp() {
  return render(<App modules={modules} />);
}

export async function openWorkout() {
  const launcher = await screen.findByRole('link', { name: /Дневник тренировок/ });
  fireEvent.click(launcher);
  await screen.findByRole('heading', { name: 'Дневник тренировок' });
}

export async function clickAction(name: string | RegExp) {
  const control = await screen.findByRole('button', { name });
  fireEvent.click(control);
}

export function restoreTestMocks() {
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
}
