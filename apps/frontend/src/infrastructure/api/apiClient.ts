import axios from "axios";
import { readStoredToken } from "./apiToken";
import { toApiError } from "./apiError";

const TOKEN_HEADER = "X-Session-Insights-Token";

const apiClient = axios.create({
  baseURL: "/api/v1",
  timeout: 30_000,
});

apiClient.interceptors.request.use((config) => {
  const token = readStoredToken();
  if (token) {
    config.headers.set(TOKEN_HEADER, token);
  }
  return config;
});

apiClient.interceptors.response.use(
  (response) => response,
  async (error: unknown) => {
    // Blob responses (downloads) hold the ProblemDetails as a Blob: decode it so the mapper can read it.
    if (axios.isAxiosError(error) && error.response?.data instanceof Blob) {
      try {
        error.response.data = JSON.parse(await error.response.data.text());
      } catch {
        error.response.data = undefined;
      }
    }
    return Promise.reject(toApiError(error));
  },
);

export { apiClient };
