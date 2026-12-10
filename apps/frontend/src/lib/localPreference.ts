import { useCallback, useSyncExternalStore } from "react";

const listeners = new Set<() => void>();
// Used only when storage throws, so a choice still applies for this page view.
const memory = new Map<string, string>();

const subscribe = (listener: () => void) => {
  listeners.add(listener);
  window.addEventListener("storage", listener);
  return () => {
    listeners.delete(listener);
    window.removeEventListener("storage", listener);
  };
};

const readRaw = (key: string): string | null => {
  try {
    return window.localStorage.getItem(key);
  } catch {
    return memory.get(key) ?? null;
  }
};

/** Reads a stored choice, falling back to the default for a missing or unknown value. */
export const readPreference = <T extends string>(key: string, fallback: T, allowed: readonly T[]): T => {
  const raw = readRaw(key);
  return allowed.find((value) => value === raw) ?? fallback;
};

/** A choice kept in localStorage, shared by every component that reads the same key. */
export const useLocalPreference = <T extends string>(key: string, fallback: T, allowed: readonly T[]) => {
  const raw = useSyncExternalStore(
    subscribe,
    () => readRaw(key),
    () => null,
  );
  const value = allowed.find((candidate) => candidate === raw) ?? fallback;

  const setValue = useCallback(
    (next: T) => {
      try {
        window.localStorage.setItem(key, next);
      } catch {
        // Storage unavailable (private mode): the choice lasts only until the next load.
        memory.set(key, next);
      }
      listeners.forEach((listener) => listener());
    },
    [key],
  );

  return [value, setValue] as const;
};
