import { useCallback, useEffect, useRef, useState, type ReactElement } from 'react';
import { Outlet } from 'react-router';
import { ApiError } from '../../platform/api';
import { invalidateAccess, useModuleAccess } from '../../platform/moduleAccess';
import { LoadErrorScreen, LoadingScreen, SessionExpiredScreen } from '../../platform/screens';
import { workoutApi, type Change, type Command, type Session, type State } from './api';
import type { HistoryView, ReviewInput, WorkoutContext } from './context';

type ScreenState =
  | { kind: 'loading' }
  | { kind: 'error' }
  | { kind: 'expired' }
  | { kind: 'ready'; data: State };

export function WorkoutLayout(): ReactElement {
  const access = useModuleAccess();
  const [screen, setScreen] = useState<ScreenState>({ kind: 'loading' });
  const [epoch, setEpoch] = useState(0);
  const [busy, setBusy] = useState(false);
  const [review, setReview] = useState<ReviewInput | null>(null);
  const [reviewFocus, setReviewFocus] = useState<string | null>(null);
  const [history, setHistory] = useState<Session[] | null>(null);
  const [historyView, setHistoryView] = useState<HistoryView>({ exerciseId: '', scroll: 0 });
  const ready = useRef(false);
  const inFlight = useRef(false);
  const retryOperations = useRef(new Map<string, Change>());
  const historyRequest = useRef<Promise<void> | null>(null);

  useEffect(() => {
    ready.current = true;
    return () => { ready.current = false; };
  }, []);

  useEffect(() => {
    let current = true;
    void workoutApi.state().then(
      (data) => { if (current) setScreen({ kind: 'ready', data }); },
      (error: unknown) => {
        if (!current) return;
        const invalid = invalidateAccess(access, error);
        const expired = error instanceof ApiError && error.status === 401;
        setScreen({ kind: invalid && expired ? 'expired' : 'error' });
      },
    );
    return () => { current = false; };
  }, [access, epoch]);

  const onError = useCallback((error: unknown): boolean => {
    const invalid = invalidateAccess(access, error);
    if (invalid && ready.current) {
      retryOperations.current.clear();
      setHistory(null);
      setReview(null);
      setScreen({ kind: error instanceof ApiError && error.status === 401 ? 'expired' : 'error' });
    }
    return invalid;
  }, [access]);

  async function refresh(): Promise<State> {
    const data = await workoutApi.state();
    if (ready.current) setScreen({ kind: 'ready', data });
    return data;
  }

  async function run(command: Command, retry = true): Promise<State | null> {
    if (screen.kind !== 'ready' || inFlight.current) return null;
    inFlight.current = true;
    setBusy(true);
    const signature = JSON.stringify(command);
    const change = (retry ? retryOperations.current.get(signature) : undefined) ?? {
      operationId: crypto.randomUUID(),
      version: screen.data.version,
    };
    try {
      const data = await workoutApi.change(command, change);
      retryOperations.current.delete(signature);
      if (ready.current) {
        setScreen({ kind: 'ready', data });
        if (command.kind === 'finish') setHistory(null);
      }
      return data;
    } catch (error) {
      if (error instanceof ApiError && (error.status === 0 || error.status >= 500 || error.status === 200)) {
        retryOperations.current.set(signature, change);
      } else {
        retryOperations.current.delete(signature);
      }
      throw error;
    } finally {
      inFlight.current = false;
      if (ready.current) setBusy(false);
    }
  }

  const loadHistory = useCallback((): Promise<void> => {
    if (historyRequest.current) return historyRequest.current;
    const request = workoutApi.history().then((result) => {
      if (ready.current) setHistory(result);
    }).finally(() => { historyRequest.current = null; });
    historyRequest.current = request;
    return request;
  }, []);

  if (screen.kind === 'loading') return <LoadingScreen />;
  if (screen.kind === 'expired') return <SessionExpiredScreen />;
  if (screen.kind === 'error') {
    return <LoadErrorScreen onRetry={() => {
      setScreen({ kind: 'loading' });
      setEpoch((value) => value + 1);
    }} />;
  }

  const context: WorkoutContext = {
    state: screen.data, busy, run, refresh, onError,
    review, setReview, reviewFocus, setReviewFocus,
    history, loadHistory, historyView, setHistoryView,
  };
  return <Outlet context={context} />;
}
