import { isAxiosError } from "axios";
import { z } from "zod";

const problemDetailsSchema = z.object({
  type: z.string().optional(),
  title: z.string().optional(),
  status: z.number().optional(),
  detail: z.string().optional(),
  code: z.string().optional(),
});

/** Typed error produced by the response interceptor for every failed API call (RFC 9457 ProblemDetails aware). */
export class ApiError extends Error {
  readonly status: number | null;
  readonly title: string;
  readonly detail: string | null;
  /** Machine-readable ProblemDetails extension, e.g. `session_active`. */
  readonly code: string | null;

  constructor(
    message: string,
    status: number | null,
    title: string,
    detail: string | null,
    code: string | null = null,
  ) {
    super(message);
    this.name = "ApiError";
    this.status = status;
    this.title = title;
    this.detail = detail;
    this.code = code;
  }
}

const OPEN_FROM_LAUNCHER_TITLE = "Session Insights needs to be opened from the Start Menu or the tray icon";
const OPEN_FROM_LAUNCHER_DETAIL = "Open Session Insights from the Start Menu or the tray icon.";

export const toApiError = (error: unknown): ApiError => {
  if (error instanceof ApiError) return error;
  if (isAxiosError(error)) {
    const status = error.response?.status ?? null;
    if (status === 401) {
      return new ApiError(OPEN_FROM_LAUNCHER_DETAIL, status, OPEN_FROM_LAUNCHER_TITLE, OPEN_FROM_LAUNCHER_DETAIL);
    }
    const parsed = problemDetailsSchema.safeParse(error.response?.data);
    const problem = parsed.success ? parsed.data : undefined;
    const title = problem?.title ?? (status === null ? "Cannot reach the Session Insights service" : "Request failed");
    const detail = problem?.detail ?? null;
    return new ApiError(detail ?? title, status, title, detail, problem?.code ?? null);
  }
  return new ApiError(error instanceof Error ? error.message : "Unexpected error", null, "Unexpected error", null);
};

export const isApiError = (error: unknown, status?: number): error is ApiError =>
  error instanceof ApiError && (status === undefined || error.status === status);
