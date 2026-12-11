import { useLayoutEffect, useState, type RefObject } from "react";

/** The content width of an element in px, kept up to date. `fallback` is used where nothing can be measured (tests). */
export const useElementWidth = (ref: RefObject<HTMLElement | null>, fallback: number): number => {
  const [width, setWidth] = useState(fallback);
  useLayoutEffect(() => {
    const element = ref.current;
    if (!element || typeof ResizeObserver === "undefined") return;
    // The observer reports the size once as soon as it starts observing. An element without layout (0 px) keeps the fallback.
    const observer = new ResizeObserver(() => {
      if (element.clientWidth > 0) setWidth(element.clientWidth);
    });
    observer.observe(element);
    return () => observer.disconnect();
  }, [ref, fallback]);
  return width;
};
