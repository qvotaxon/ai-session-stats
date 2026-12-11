const MAX_ENTRIES = 20;

const positions = new Map<string, number>();

/** Remembers the list's scroll position per filter set, keeping only the last 20 filter sets. */
export const rememberScroll = (key: string, top: number) => {
  positions.delete(key);
  positions.set(key, top);
  const oldest = positions.keys().next();
  if (positions.size > MAX_ENTRIES && !oldest.done) positions.delete(oldest.value);
};

export const recallScroll = (key: string): number => positions.get(key) ?? 0;

/** Test hook. */
export const scrollMemorySize = () => positions.size;
