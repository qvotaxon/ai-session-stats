import { useEffect, useState } from "react";
import { useMediaQuery } from "@/lib/useMediaQuery";

const COUNT_UP_MS = 600;

/**
 * Counts a key value up from 0 to `target` once per mount, on the first render of the component using it (docs/design-system/motion.md, "Count-up").
 * A later change of `target`, such as a refresh, shows the new value without counting again. Under reduced motion
 * the final value is shown at once. `settled` is true when `value` is the final value.
 */
export const useCountUp = (target: number, durationMs = COUNT_UP_MS) => {
  const reducedMotion = useMediaQuery("(prefers-reduced-motion: reduce)");
  const [progress, setProgress] = useState(0);
  const [done, setDone] = useState(false);

  useEffect(() => {
    if (reducedMotion || done) return;
    let start: number | undefined;
    let frame = requestAnimationFrame(function tick(now) {
      start ??= now;
      const elapsed = Math.min(1, (now - start) / durationMs);
      setProgress(elapsed);
      if (elapsed < 1) frame = requestAnimationFrame(tick);
      else setDone(true);
    });
    return () => cancelAnimationFrame(frame);
  }, [reducedMotion, done, durationMs]);

  const settled = reducedMotion || done;
  return { value: settled ? target : target * (1 - (1 - progress) ** 3), settled };
};
