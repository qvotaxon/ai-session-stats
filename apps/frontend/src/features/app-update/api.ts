import { z } from "zod";
import { apiClient } from "@/infrastructure/api";

/** The fixed codes the server reports for the last check (ADR-0024). Never a path or a response body. */
export const APP_UPDATE_ERRORS = [
  "none",
  "not-checked",
  "rate-limited",
  "not-ready",
  "unreachable",
  "invalid-release",
  "source-install",
] as const;

export type AppUpdateError = (typeof APP_UPDATE_ERRORS)[number];

const tagSchema = z.string().regex(/^v\d+\.\d+\.\d+$/);

const appUpdateSchema = z.object({
  currentVersion: z.string(),
  latestVersion: z
    .string()
    .regex(/^\d+\.\d+\.\d+$/)
    .nullable(),
  latestTag: tagSchema.nullable(),
  available: z.boolean(),
  error: z.enum(APP_UPDATE_ERRORS),
  checkedAt: z.string().nullable(),
  /** False on a source install: it makes no GitHub request and cannot update itself. */
  canUpdate: z.boolean(),
});

const appUpdateCheckSchema = appUpdateSchema.extend({
  /** False when the server answered from its last check, made less than 15 minutes ago. */
  fresh: z.boolean(),
});

const versionSchema = z.object({ version: z.string() });

export type AppUpdate = z.infer<typeof appUpdateSchema>;
export type AppUpdateCheck = z.infer<typeof appUpdateCheckSchema>;

export const appUpdateSchemas = { state: appUpdateSchema, check: appUpdateCheckSchema, version: versionSchema };

const ERROR_TEXTS: Record<Exclude<AppUpdateError, "none">, string> = {
  "not-checked": "Not checked yet.",
  "rate-limited": "GitHub's rate limit was reached. Try again after it resets.",
  "not-ready": "The latest release is not ready for update yet. Try again later.",
  unreachable: "GitHub could not be reached. Try again later.",
  "invalid-release": "GitHub did not return a supported stable release.",
  "source-install": "This is a source install. It does not check for updates and cannot update itself.",
};

/** The text for a check error code; null for `none`. */
export const appUpdateErrorText = (error: AppUpdateError): string | null =>
  error === "none" ? null : ERROR_TEXTS[error];

export const appUpdateApi = {
  /** The server's last result. Makes no GitHub call. */
  async get(signal?: AbortSignal): Promise<AppUpdate> {
    const { data } = await apiClient.get<unknown>("/app/update", { signal });
    return appUpdateSchema.parse(data);
  },

  /** A live check. Within 15 minutes of the last one the server returns that result with `fresh: false`. */
  async check(): Promise<AppUpdateCheck> {
    const { data } = await apiClient.post<unknown>("/app/update/check");
    return appUpdateCheckSchema.parse(data);
  },

  /** Starts the update to `tag`, which must be the available one. The server refuses with 409 and a fixed reason. */
  async start(tag: string): Promise<void> {
    await apiClient.post("/app/update", { tag: tagSchema.parse(tag) });
  },

  /** The version the server answers with. It is outside /api, like /startup, and needs no token. */
  async version(signal?: AbortSignal): Promise<string> {
    const response = await fetch("/version", { signal, cache: "no-store" });
    if (!response.ok) throw new Error("Session Insights did not answer.");
    return versionSchema.parse(await response.json()).version;
  },
};
