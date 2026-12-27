import { QueryClient } from "@tanstack/react-query";
import { isApiError } from "./apiError";

export const createQueryClient = () =>
  new QueryClient({
    defaultOptions: {
      // The server runs on this machine, so the browser's `offline` event says nothing about it. The library default
      // would hold a request back until `online`: a withdrawal waits unseen and is lost when the page closes, and a
      // report or app update starts later by itself. Run or fail now.
      mutations: { networkMode: "always" },
      queries: {
        networkMode: "always",
        refetchOnWindowFocus: true,
        // A 4xx will not heal by retrying; a dropped connection might.
        retry: (failureCount, error) => (isApiError(error) && error.status !== null ? false : failureCount < 1),
        staleTime: 5_000,
      },
    },
  });

export const queryClient = createQueryClient();
