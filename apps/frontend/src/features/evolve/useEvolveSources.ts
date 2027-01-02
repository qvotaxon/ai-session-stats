import { useQuery } from "@tanstack/react-query";
import { sessionsApi } from "@/features/sessions/api/sessionsApi";
import { sessionKeys } from "@/features/sessions/hooks/useSessions";
import type { SessionSource } from "@/features/sessions/schemas";
import { useEvolveProjects } from "./useEvolveProjects";

/**
 * What the chosen scope draws its requests from: the CLIs whose sessions are used, and for a project its number of
 * sessions per CLI. Both are empty while that is not known.
 */
export const useEvolveSources = (scope: "session" | "project", sessionId: string, projectId: string) => {
  const session = useQuery({
    queryKey: sessionKeys.detail(sessionId),
    queryFn: ({ signal }) => sessionsApi.get(sessionId, signal),
    enabled: scope === "session" && sessionId !== "",
  });
  const projects = useEvolveProjects();

  if (scope === "session") {
    const source = sessionId ? session.data?.source : undefined;
    return { sources: source ? [source] : [], counts: undefined };
  }

  const project = projects.data?.find((candidate) => candidate.id === projectId);
  const claude = project?.claudeSessionCount ?? 0;
  const copilot = project?.copilotSessionCount ?? 0;
  const sources: SessionSource[] = [];
  if (claude > 0) sources.push("claude");
  if (copilot > 0) sources.push("copilot");
  return { sources, counts: { claude, copilot } };
};
