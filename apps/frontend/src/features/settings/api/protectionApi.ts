import { z } from "zod";
import { apiClient } from "@/infrastructure/api";

const protectionSchema = z.object({
  state: z.enum(["enabled", "partial", "disabled", "unavailable"]),
  reason: z.string().nullable(),
  rules: z.array(z.string()),
  /** The rules among `rules` that are not in the settings file yet: what an add would write. */
  missing: z.array(z.string()),
});

export type Protection = z.infer<typeof protectionSchema>;

/** The opt-in deny rules for Claude Code's settings. The write calls send nothing: the server decides the rules. */
export const protectionApi = {
  async get(signal?: AbortSignal): Promise<Protection> {
    const { data } = await apiClient.get<unknown>("/claude/protection", { signal });
    return protectionSchema.parse(data);
  },

  async enable(): Promise<Protection> {
    const { data } = await apiClient.post<unknown>("/claude/protection");
    return protectionSchema.parse(data);
  },

  async disable(): Promise<Protection> {
    const { data } = await apiClient.delete<unknown>("/claude/protection");
    return protectionSchema.parse(data);
  },
};
