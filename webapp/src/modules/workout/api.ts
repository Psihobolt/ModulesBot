import { api } from '../../platform/api';

export type SetDto = { id: string; weightGrams: number; reps: number; performedAt: string };
export type Exercise = {
  id: string;
  name: string;
  personal: boolean;
  stepGrams: number;
  previousDate: string | null;
  previousSets: SetDto[];
};
export type Entry = { exerciseId: string; name: string; sets: SetDto[] };
export type Session = {
  id: string;
  date: string;
  timeZone: string;
  startedAt: string;
  finishedAt: string | null;
  entries: Entry[];
};
export type State = {
  version: number;
  exercises: Exercise[];
  active: Session | null;
  completedCount: number;
  lastCompleted: Session | null;
};

export type Change = { operationId: string; version: number };
export type SetInput = Pick<SetDto, 'weightGrams' | 'reps'>;
type Selection = { exerciseId: string; name: null } | { exerciseId: null; name: string };
export type Command =
  | { kind: 'start'; timeZone: string }
  | ({ kind: 'pick'; sessionId: string } & Selection)
  | { kind: 'step'; exerciseId: string; stepGrams: number }
  | ({ kind: 'addSet'; sessionId: string; exerciseId: string } & SetInput)
  | ({ kind: 'editSet'; sessionId: string; setId: string } & SetInput)
  | { kind: 'removeSet'; sessionId: string; setId: string }
  | { kind: 'finish'; sessionId: string; confirmEmpty: boolean; finishedAt: string }
  | { kind: 'removeSession'; sessionId: string };

export const workoutApi = {
  state: () => api.get<State>('/workout/state'),
  history: () => api.get<Session[]>('/workout/history'),
  change(command: Command, change: Change): Promise<State> {
    switch (command.kind) {
      case 'start':
        return api.post('/workout/sessions', { ...change, timeZone: command.timeZone });
      case 'pick':
        return api.post(`/workout/sessions/${command.sessionId}/exercises`, {
          ...change, exerciseId: command.exerciseId, name: command.name,
        });
      case 'step':
        return api.put(`/workout/exercises/${command.exerciseId}/step`, { ...change, stepGrams: command.stepGrams });
      case 'addSet':
        return api.post(`/workout/sessions/${command.sessionId}/sets`, {
          ...change, exerciseId: command.exerciseId, weightGrams: command.weightGrams, reps: command.reps,
        });
      case 'editSet':
        return api.put(`/workout/sessions/${command.sessionId}/sets/${command.setId}`, {
          ...change, weightGrams: command.weightGrams, reps: command.reps,
        });
      case 'removeSet':
        return api.post(`/workout/sessions/${command.sessionId}/sets/${command.setId}/remove`, change);
      case 'finish':
        return api.post(`/workout/sessions/${command.sessionId}/finish`, {
          ...change, confirmEmpty: command.confirmEmpty, finishedAt: command.finishedAt,
        });
      case 'removeSession':
        return api.post(`/workout/sessions/${command.sessionId}/remove`, change);
    }
  },
};
