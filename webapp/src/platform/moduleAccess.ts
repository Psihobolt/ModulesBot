import { createContext, useContext } from 'react';
import { ApiError } from './api';

export const ModuleAccessContext = createContext<{
  onForbidden: () => void;
  onExpired: () => void;
} | null>(null);

export function useModuleAccess() {
  return useContext(ModuleAccessContext);
}

export function invalidateAccess(access: ReturnType<typeof useModuleAccess>, error: unknown): boolean {
  if (!(error instanceof ApiError)) return false;
  if (error.status === 401) {
    access?.onExpired();
    return true;
  }
  if (error.status === 403) {
    access?.onForbidden();
    return true;
  }
  return false;
}
