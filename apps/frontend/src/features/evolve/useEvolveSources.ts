import { useQuery } from "@tanstack/react-query";
import { sessionsApi } from "@/features/sessions/api/sessionsApi";
import { sessionKeys } from "@/features/sessions/hooks/useSessions";
import type { SessionSource } from "@/features/sessions/schemas";
import { useEvolveProjects } from "./useEvolveProjects";

const ALL_SOURCES: SessionSource[] = ["claude", "copilot"];

/**
 * What the chosen scope draws its requests from: the CLIs whose sessions are used, for a project its number of
 * sessions per CLI, and whether the chosen project is no longer in the list.
 */
export const useEvolveSources = (
  scope: "session" | "project",
  sessionId: string,
  projectId: string,
  listedSource: SessionSource | undefined,
) => {
  const session = useQuery({
    queryKey: sessionKeys.detail(sessionId),
    queryFn: ({ signal }) => sessionsApi.get(sessionId, signal),
    enabled: scope === "session" && sessionId !== "",
  });
  const projects = useEvolveProjects();

  if (scope === "session") {
    // Until the lookup answers, the list item the user chose says which CLI it is.
    const source = sessionId ? (session.data?.source ?? listedSource) : undefined;
    // A direct link has no list item: while the CLI is unknown, every flagged folder is warned about, rather than none.
    const sources = source ? [source] : sessionId ? ALL_SOURCES : [];
    return { sources, counts: undefined, projectGone: false };
  }

  const project = projects.data?.find((candidate) => candidate.id === projectId);
  const claude = project?.claudeSessionCount ?? 0;
  const copilot = project?.copilotSessionCount ?? 0;
  const sources: SessionSource[] = [];
  if (claude > 0) sources.push("claude");
  if (copilot > 0) sources.push("copilot");
  const projectGone = projectId !== "" && projects.data !== undefined && !project;
  return { sources, counts: { claude, copilot }, projectGone };
};
