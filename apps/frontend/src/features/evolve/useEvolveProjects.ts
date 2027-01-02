import { useQuery } from "@tanstack/react-query";
import { evolveApi } from "./evolveApi";

export const useEvolveProjects = () =>
  useQuery({ queryKey: ["evolve", "projects"], queryFn: ({ signal }) => evolveApi.projects(signal) });
