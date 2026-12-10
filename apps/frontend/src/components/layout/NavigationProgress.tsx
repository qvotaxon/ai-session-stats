import { useRouterState } from "@tanstack/react-router";

/** A 2 px brand line at the bottom edge of the top bar while a navigation is in flight (decorative). */
export const NavigationProgress = () => {
  const navigating = useRouterState({ select: (state) => state.status === "pending" || state.isLoading });
  if (!navigating) return null;
  return (
    <div data-testid="navigation-progress" className="absolute inset-x-0 bottom-0 h-0.5 overflow-hidden" aria-hidden>
      <div className="si-progress h-full w-1/3 bg-brand" />
    </div>
  );
};
