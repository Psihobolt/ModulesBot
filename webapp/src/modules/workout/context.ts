import { useOutletContext } from 'react-router';
import type { Command, Session, State } from './api';

export type ReviewInput = { sessionId: string; proposed: number; edited: string | null };
export type HistoryView = { exerciseId: string; scroll: number };

export type WorkoutContext = {
  state: State;
  busy: boolean;
  run(command: Command, retry?: boolean): Promise<State | null>;
  refresh(): Promise<State>;
  onError(error: unknown): boolean;
  review: ReviewInput | null;
  setReview(review: ReviewInput): void;
  reviewFocus: string | null;
  setReviewFocus(id: string | null): void;
  history: Session[] | null;
  loadHistory(): Promise<void>;
  historyView: HistoryView;
  setHistoryView(view: HistoryView): void;
};

export function useWorkout(): WorkoutContext {
  return useOutletContext<WorkoutContext>();
}
