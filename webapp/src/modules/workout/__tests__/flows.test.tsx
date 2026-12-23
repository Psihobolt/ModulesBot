import { act, cleanup, fireEvent, screen, waitFor, within } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { pressBackWhenReady, tg } from '../../../platform/__tests__/fakeTelegram';
import { ME, deferred, expectText, jsonResponse, problemResponse } from '../../../platform/__tests__/testUtils';
import {
  clickAction, entry, fakeApi, openWorkout, press, PRESS, PRESS_ID, renderApp, restoreTestMocks,
  session, set, SESSION_ID, SET_ID, squat, SQUAT, SQUAT_ID, state,
} from './fixtures';

vi.mock('../../../platform/telegram', async () => ({
  telegram: (await import('../../../platform/__tests__/fakeTelegram')).fakeTelegram,
}));

const sessionPath = `/workout/sessions/${SESSION_ID}`;
const setPath = `${sessionPath}/sets/${SET_ID}`;

beforeEach(() => {
  tg.reset();
  localStorage.clear();
});
afterEach(() => {
  cleanup();
  restoreTestMocks();
});

async function selectBench() {
  await clickAction('Продолжить тренировку');
  fireEvent.click(await screen.findByRole('link', { name: new RegExp(PRESS) }));
  await screen.findByLabelText('Вес, кг');
}

function draft(kg: string, reps: string) {
  fireEvent.change(screen.getByLabelText('Вес, кг'), { target: { value: kg } });
  fireEvent.change(screen.getByLabelText('Повторения'), { target: { value: reps } });
}

describe('Workout shell and direct start', () => {
  it.each([{ available: null }, { available: ['movienight'] }])('opens MovieNight alone for a legacy or unauthorized profile', async ({ available }) => {
    const api = fakeApi({}, available);
    renderApp();

    await screen.findByRole('heading', { name: 'Мои группы' });
    expect(screen.queryByText('Дневник тренировок')).not.toBeInTheDocument();
    expect(api.requests('GET', '/workout/state')).toHaveLength(0);
    expect(tg.backHandlerCount).toBe(0);
  });

  it('keeps the existing MovieNight invite deep link when both modules are available', async () => {
    tg.setStartParam('movienight_join_AB12cd34EF');
    fakeApi({
      'GET /movienight/invites/AB12cd34EF': () => jsonResponse({
        groupName: 'Кино в пятницу',
        memberNames: ['Вера'],
        alreadyMember: false,
        groupId: null,
      }),
    });
    renderApp();

    await expectText('Приглашение в группу «Кино в пятницу»');
    await pressBackWhenReady();
    expect(await screen.findByRole('link', { name: /Дневник тренировок/ })).toBeVisible();
  });

  it('opens the empty free workout directly and submits start only once while a reply is pending', async () => {
    const starting = deferred<Response>();
    const api = fakeApi({
      'GET /workout/state': () => jsonResponse(state()),
      'POST /workout/sessions': () => starting.promise,
    });
    renderApp();

    await openWorkout();
    const start = await screen.findByRole('button', { name: 'Начать тренировку' });
    act(() => {
      start.click();
      start.click();
    });
    expect(api.requests('POST', '/workout/sessions')).toHaveLength(1);
    expect(api.requests('POST', '/workout/sessions')[0]?.body).toMatchObject({
      version: 0, operationId: expect.any(String), timeZone: expect.any(String),
    });
    starting.resolve(jsonResponse(state({ version: 1, active: session() })));
    expect(await screen.findByRole('button', { name: 'Добавить упражнение' })).toBeVisible();
    expect(screen.queryByText('Вид тренировки')).not.toBeInTheDocument();
  });

  it('refreshes module availability after Workout access is revoked and drops the private route', async () => {
    let allowed = true;
    const api = fakeApi({
      'GET /platform/me': () => jsonResponse({ ...ME, availableModules: allowed ? ['movienight', 'workout'] : ['movienight'] }),
      'GET /workout/state': () => allowed
        ? jsonResponse(state({ version: 3, active: session({ entries: [entry(press, [set()])] }) }))
        : problemResponse(403, 'workout_forbidden'),
    });
    renderApp();

    const link = await screen.findByRole('link', { name: /Дневник тренировок/ });
    await expectText('Тренировка идёт');
    allowed = false;
    fireEvent.click(link);

    expect(await screen.findByRole('heading', { name: 'Мои группы' })).toBeVisible();
    expect(screen.queryByText('Дневник тренировок')).not.toBeInTheDocument();
    expect(screen.queryByText(PRESS)).not.toBeInTheDocument();
    expect(api.requests('GET', '/platform/me')).toHaveLength(2);
  });

  it('re-reads the active workout after reopening and cleans old Telegram handlers', async () => {
    const api = fakeApi({ 'GET /workout/state': () => jsonResponse(state({ version: 4, active: session({ entries: [entry(press, [set()])] }) })) });
    const first = renderApp();
    await openWorkout();
    await selectBench();
    expect(await screen.findByRole('button', { name: /60\s*кг\s*×\s*10/ })).toBeVisible();
    first.unmount();
    expect(tg.mainHandlerCount).toBe(0);
    expect(tg.backHandlerCount).toBe(0);

    renderApp();
    await openWorkout();
    await selectBench();
    expect(await screen.findByRole('button', { name: /60\s*кг\s*×\s*10/ })).toBeVisible();
    expect(api.requests('POST', '/workout/sessions')).toHaveLength(0);
  });
});

describe('Workout catalog and editing', () => {
  it('warns about a case-insensitive duplicate and lets the user open that existing exercise', async () => {
    const current = state({ version: 1, active: session() });
    const api = fakeApi({
      'GET /workout/state': () => jsonResponse(current),
      [`POST ${sessionPath}/exercises`]: () => jsonResponse(state({ version: 2, active: session({ entries: [entry(press)] }) })),
    });
    renderApp();

    await openWorkout();
    await clickAction('Продолжить тренировку');
    await clickAction('Добавить упражнение');
    const search = await screen.findByLabelText('Поиск по названию');
    fireEvent.change(search, { target: { value: '  ЖИМ ШТАНГИ ЛЁЖА  ' } });
    await clickAction(/Создать.*ЖИМ ШТАНГИ ЛЁЖА/);

    expect(await screen.findByText(/Такое упражнение уже есть/)).toBeVisible();
    expect(api.requests('POST', `${sessionPath}/exercises`)).toHaveLength(0);
    await clickAction('Выбрать упражнение');
    expect(api.requests('POST', `${sessionPath}/exercises`)[0]?.body).toMatchObject({ exerciseId: PRESS_ID, name: null });
    expect(await screen.findByLabelText('Вес, кг')).toBeVisible();
  });

  it('uses the search text for a new personal exercise and opens its first approach', async () => {
    const name = 'Жим гантелей нейтральным хватом';
    const current = state({ version: 1, active: session() });
    const personalized = { ...press, id: 'personal-exercise', name, personal: true };
    const api = fakeApi({
      'GET /workout/state': () => jsonResponse(current),
      [`POST ${sessionPath}/exercises`]: () => jsonResponse(state({
        version: 2, active: session({ entries: [entry(personalized)] }), exercises: [press, personalized],
      })),
    });
    renderApp();

    await openWorkout();
    await clickAction('Продолжить тренировку');
    await clickAction('Добавить упражнение');
    fireEvent.change(await screen.findByLabelText('Поиск по названию'), { target: { value: name } });
    await clickAction(`Создать «${name}»`);
    expect(await screen.findByLabelText('Название')).toHaveValue(name);
    await clickAction('Создать упражнение');

    expect(await screen.findByRole('heading', { name })).toBeVisible();
    expect(await screen.findByLabelText('Вес, кг')).toHaveValue('');
    expect(api.requests('POST', `${sessionPath}/exercises`)[0]?.body).toMatchObject({ exerciseId: null, name });
  });

  it('prompts before discarding a changed set and does not send it', async () => {
    const api = fakeApi({ 'GET /workout/state': () => jsonResponse(state({ version: 2, active: session({ entries: [entry(press)] }) })) });
    renderApp();

    await openWorkout();
    await selectBench();
    draft('42,5', '9');
    await clickAction('К списку упражнений');
    await clickAction('Остаться');
    expect(screen.getByLabelText('Вес, кг')).toHaveValue('42,5');
    expect(screen.getByLabelText('Повторения')).toHaveValue('9');

    await clickAction('К списку упражнений');
    await clickAction('Выйти без сохранения');
    expect(await screen.findByRole('button', { name: 'Добавить упражнение' })).toBeVisible();
    expect(api.requests('POST', `${sessionPath}/sets`)).toHaveLength(0);
  });

  it('keeps the visible draft and operation key on a transport retry', async () => {
    const current = state({ version: 2, active: session({ entries: [entry(press)] }) });
    let requests = 0;
    const api = fakeApi({
      'GET /workout/state': () => jsonResponse(current),
      [`POST ${sessionPath}/sets`]: () => {
        requests += 1;
        if (requests === 1) return Promise.reject(new TypeError('network disconnected'));
        return jsonResponse(state({ version: 3, active: session({ entries: [entry(press, [set({ weightGrams: 42500, reps: 9 })])] }) }));
      },
    });
    renderApp();

    await openWorkout();
    await selectBench();
    draft('42,5', '9');
    await clickAction('Подтвердить подход');
    await expectText('Не удалось подтвердить сохранение');
    expect(screen.getByLabelText('Вес, кг')).toHaveValue('42,5');
    expect(screen.getByLabelText('Повторения')).toHaveValue('9');
    expect(screen.queryByRole('button', { name: /42,5\s*кг\s*×\s*9/ })).not.toBeInTheDocument();

    await clickAction('Повторить');
    expect(await screen.findByRole('button', { name: /42,5\s*кг\s*×\s*9/ })).toBeVisible();
    const sent = api.requests('POST', `${sessionPath}/sets`);
    expect(sent).toHaveLength(2);
    expect(sent[1]?.body).toEqual(sent[0]?.body);
    expect(sent[0]?.body).toMatchObject({ weightGrams: 42500, reps: 9, exerciseId: PRESS_ID, version: 2, operationId: expect.any(String) });
  });

  it('explains why a draft cannot be saved after another window closes the workout', async () => {
    const active = session({ entries: [entry(press, [set()])] });
    let server = state({ version: 2, active });
    const api = fakeApi({
      'GET /workout/state': () => jsonResponse(server),
      [`PUT ${setPath}`]: () => {
        server = state({ version: 3, completedCount: 1, lastCompleted: { ...active, finishedAt: '2026-12-20T21:10:00Z' } });
        return problemResponse(409, 'stale_state');
      },
    });
    renderApp();

    await openWorkout();
    await selectBench();
    await clickAction(/60\s*кг\s*×\s*10/);
    draft('65', '10');
    await clickAction('Сохранить правку');
    await expectText('Этот подход сохранить нельзя');
    expect(api.requests('PUT', setPath)).toHaveLength(1);
  });

  it.each([false, true])('shows both versions and only writes again after explicit confirmation (%s)', async (correctAgain) => {
    const stale = state({ version: 2, active: session({ entries: [entry(press, [set()])] }) });
    const latest = state({ version: 3, active: session({ entries: [entry(press, [set({ reps: 12 })])] }) });
    let server = stale;
    let requests = 0;
    const api = fakeApi({
      'GET /workout/state': () => jsonResponse(server),
      [`PUT ${setPath}`]: () => {
        requests += 1;
        if (requests === 1) {
          server = latest;
          return problemResponse(409, 'stale_state');
        }
        return jsonResponse(state({ version: 4, active: session({ entries: [entry(press, [set({ weightGrams: 65000 })])] }) }));
      },
    });
    renderApp();

    await openWorkout();
    await selectBench();
    await clickAction(/60\s*кг\s*×\s*10/);
    draft('65', '10');
    await clickAction('Сохранить правку');
    expect(await screen.findByRole('heading', { name: 'Подход изменился' })).toBeVisible();
    await expectText('Сейчас в дневнике');
    await expectText('Твой ввод');
    expect(screen.getByText(/60\s*кг\s*×\s*12/)).toBeVisible();
    expect(screen.getByText(/65\s*кг\s*×\s*10/)).toBeVisible();

    if (correctAgain) {
      await clickAction('Вернуться к своему вводу');
      expect(await screen.findByLabelText('Вес, кг')).toHaveValue('65');
      expect(screen.getByLabelText('Повторения')).toHaveValue('10');
      expect(api.requests('PUT', setPath)).toHaveLength(1);
      await clickAction('Сохранить правку');
      expect(await screen.findByRole('button', { name: /65\s*кг\s*×\s*10/ })).toBeVisible();
      const writes = api.requests('PUT', setPath);
      expect(writes).toHaveLength(2);
      expect(writes[1]?.body).toMatchObject({ version: 3, weightGrams: 65000, reps: 10 });
      expect(writes[1]?.body?.operationId).not.toEqual(writes[0]?.body?.operationId);
    } else {
      await clickAction('Принять актуальный подход');
      expect(await screen.findByRole('button', { name: /60\s*кг\s*×\s*12/ })).toBeVisible();
      expect(api.requests('PUT', setPath)).toHaveLength(1);
    }
  });
});

describe('Workout finish and history', () => {
  it('submits the manually selected time in the saved time zone and shows both times in the record', async () => {
    const clock = vi.spyOn(Date, 'now').mockReturnValue(Date.parse('2026-12-20T21:15:33Z'));
    const active = session({ entries: [entry(press, [set()])] });
    const saved = session({ finishedAt: '2026-12-20T21:10:00Z', entries: active.entries });
    const api = fakeApi({
      'GET /workout/state': () => jsonResponse(state({ version: 2, active })),
      'GET /workout/history': () => jsonResponse([saved]),
      [`POST ${sessionPath}/finish`]: () => jsonResponse(state({ version: 3, completedCount: 1, lastCompleted: saved })),
    });
    renderApp();

    await openWorkout();
    await clickAction('Продолжить тренировку');
    await clickAction('Завершить тренировку');
    expect(await screen.findByLabelText('Окончание тренировки')).toHaveValue('2026-12-21T00:15');
    await clickAction('Вернуться к упражнениям');
    clock.mockReturnValue(Date.parse('2026-12-20T21:17:21Z'));
    await clickAction('Завершить тренировку');
    const ending = await screen.findByLabelText('Окончание тренировки');
    expect(ending).toHaveValue('2026-12-21T00:17');
    fireEvent.change(ending, { target: { value: '2026-12-21T00:10' } });
    await clickAction('Сохранить тренировку');

    expect(await screen.findByRole('heading', { name: 'Тренировка завершена' })).toBeVisible();
    expect(api.requests('POST', `${sessionPath}/finish`)[0]?.body).toMatchObject({
      version: 2, confirmEmpty: false, finishedAt: '2026-12-20T21:10:00.000Z',
    });
    fireEvent.click(await screen.findByRole('link', { name: 'Открыть запись' }));
    await expectText('Начало');
    await expectText('Окончание');
    expect(screen.getByText('23:50')).toBeVisible();
    await expectText('00:10');
    await expectText('21.12.2026');
  });

  it('retries the same moment and operation through a repeated local minute', async () => {
    const clock = vi.spyOn(Date, 'now').mockReturnValue(Date.parse('2026-10-25T01:15:00Z'));
    const active = session({
      date: '2026-10-25', timeZone: 'Europe/Berlin', startedAt: '2026-10-24T23:00:00Z',
      entries: [entry(press, [set({ performedAt: '2026-10-25T00:10:00Z' })])],
    });
    const saved = { ...active, finishedAt: '2026-10-25T00:30:00Z' };
    let failed = false;
    const api = fakeApi({
      'GET /workout/state': () => jsonResponse(state({ version: 2, active })),
      [`POST ${sessionPath}/finish`]: () => {
        if (!failed) {
          failed = true;
          return Promise.reject(new TypeError('network disconnected'));
        }
        return jsonResponse(state({ version: 3, completedCount: 1, lastCompleted: saved }));
      },
    });
    renderApp();

    await openWorkout();
    await clickAction('Продолжить тренировку');
    await clickAction('Завершить тренировку');
    fireEvent.change(await screen.findByLabelText('Окончание тренировки'), { target: { value: '2026-10-25T02:30' } });
    await clickAction('Сохранить тренировку');
    await expectText('Не удалось подтвердить сохранение тренировки');
    clock.mockReturnValue(Date.parse('2026-10-25T01:31:00Z'));
    await clickAction('Сохранить тренировку');

    expect(await screen.findByRole('heading', { name: 'Тренировка завершена' })).toBeVisible();
    const writes = api.requests('POST', `${sessionPath}/finish`);
    expect(writes).toHaveLength(2);
    expect(writes[0]?.body).toMatchObject({ finishedAt: '2026-10-25T00:30:00.000Z' });
    expect(writes[1]?.body).toEqual(writes[0]?.body);
  });

  it('keeps the previous review separate from a replacement workout on stale state', async () => {
    vi.spyOn(Date, 'now').mockReturnValue(Date.parse('2026-12-20T21:15:33Z'));
    const active = session({ entries: [entry(press, [set()])] });
    let server = state({ version: 2, active });
    fakeApi({
      'GET /workout/state': () => jsonResponse(server),
      [`POST ${sessionPath}/finish`]: () => {
        server = state({
          version: 4, completedCount: 1,
          active: session({ id: 'replacement-workout', startedAt: '2026-12-20T21:13:00Z' }),
          lastCompleted: { ...active, finishedAt: '2026-12-20T21:10:00Z' },
        });
        return problemResponse(409, 'stale_state');
      },
    });
    renderApp();

    await openWorkout();
    await clickAction('Продолжить тренировку');
    await clickAction('Завершить тренировку');
    await clickAction('Сохранить тренировку');
    expect(await screen.findByRole('heading', { name: 'Тренировка завершена' })).toBeVisible();
    expect(screen.getByRole('link', { name: 'Открыть запись' })).toHaveAttribute('href', `/workout/history/${SESSION_ID}`);
    expect(screen.queryByRole('button', { name: 'Сохранить как посещение' })).not.toBeInTheDocument();
  });

  it('returns to the edited set on review and recalculates the total', async () => {
    vi.spyOn(Date, 'now').mockReturnValue(Date.parse('2026-12-20T21:15:33Z'));
    const api = fakeApi({
      'GET /workout/state': () => jsonResponse(state({ version: 2, active: session({ entries: [entry(press, [set()])] }) })),
      [`PUT ${setPath}`]: () => jsonResponse(state({ version: 3, active: session({
        entries: [entry(press, [set({ weightGrams: 65000 })])],
      }) })),
    });
    renderApp();

    await openWorkout();
    await clickAction('Продолжить тренировку');
    await clickAction('Завершить тренировку');
    await clickAction(/60\s*кг\s*×\s*10/);
    draft('65', '10');
    await clickAction('Сохранить правку');
    expect(await screen.findByRole('button', { name: /65\s*кг\s*×\s*10/ })).toHaveFocus();
    expect(screen.getByRole('region', { name: 'Сведения о тренировке' })).toHaveTextContent(/Общий объём · 650 кг/);
    expect(api.requests('PUT', setPath)).toHaveLength(1);
  });

  it('allows cancelling the empty workout deletion and requires confirmation to save a visit', async () => {
    vi.spyOn(Date, 'now').mockReturnValue(Date.parse('2026-12-20T21:15:33Z'));
    const active = session();
    const saved = session({ finishedAt: '2026-12-20T21:15:33Z' });
    const api = fakeApi({
      'GET /workout/state': () => jsonResponse(state({ version: 1, active })),
      [`POST ${sessionPath}/finish`]: () => jsonResponse(state({ version: 2, completedCount: 1, lastCompleted: saved })),
    });
    renderApp();

    await openWorkout();
    await clickAction('Продолжить тренировку');
    await clickAction('Завершить тренировку');
    await clickAction('Удалить тренировку');
    expect(await screen.findByRole('dialog')).toBeVisible();
    await clickAction('Отмена');
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(api.requests('POST', `${sessionPath}/remove`)).toHaveLength(0);
    expect(api.requests('POST', `${sessionPath}/finish`)).toHaveLength(0);

    await clickAction('Сохранить как посещение');
    expect(await screen.findByRole('heading', { name: 'Тренировка завершена' })).toBeVisible();
    expect(api.requests('POST', `${sessionPath}/finish`)[0]?.body).toMatchObject({ confirmEmpty: true });
  });

  it('filters completed exercises by performed sets and restores the filter after returning', async () => {
    const scrollTo = vi.spyOn(window, 'scrollTo').mockImplementation(() => {});
    const december = session({
      id: 'december-workout',
      finishedAt: '2026-12-20T21:10:00Z',
      entries: [entry(press, [set()]), entry(squat)],
    });
    const november = session({
      id: 'november-workout',
      date: '2026-11-20',
      startedAt: '2026-11-20T18:00:00Z',
      finishedAt: '2026-11-20T19:00:00Z',
      entries: [entry(squat, [set({ id: 'squat-set', weightGrams: 80000, performedAt: '2026-11-20T18:10:00Z' })])],
    });
    fakeApi({
      'GET /workout/state': () => jsonResponse(state({ completedCount: 2, lastCompleted: december })),
      'GET /workout/history': () => jsonResponse([november, december]),
    });
    renderApp();

    await openWorkout();
    fireEvent.click(await screen.findByText('Вся история'));
    expect(await screen.findByRole('heading', { name: /декабрь 2026/i })).toBeVisible();
    expect(screen.getByRole('heading', { name: /ноябрь 2026/i })).toBeVisible();
    const filter = screen.getByRole('combobox', { name: 'Упражнение' });
    fireEvent.change(filter, { target: { value: SQUAT_ID } });

    await waitFor(() => expect(screen.queryByRole('heading', { name: /декабрь 2026/i })).not.toBeInTheDocument());
    const month = within(screen.getByRole('main')).getByRole('heading', { name: /ноябрь 2026/i });
    expect(month).toBeVisible();
    vi.stubGlobal('scrollY', 160);
    fireEvent.click(screen.getByText(/20\.11\.2026/));
    const exercise = await screen.findByRole('heading', { name: SQUAT });
    expect(exercise).toBeVisible();
    expect(exercise.parentElement).toHaveFocus();
    await pressBackWhenReady();
    expect(await screen.findByRole('combobox', { name: 'Упражнение' })).toHaveValue(SQUAT_ID);
    expect(scrollTo).toHaveBeenCalledWith(0, 160);
    expect(screen.queryByRole('heading', { name: /декабрь 2026/i })).not.toBeInTheDocument();
  });
});
