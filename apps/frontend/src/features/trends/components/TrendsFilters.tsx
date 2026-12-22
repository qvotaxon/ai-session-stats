import { SegmentedControl } from "@/components/ui/segmented-control";
import {
  Select,
  SelectContent,
  SelectGroup,
  SelectItem,
  SelectLabel,
  SelectTrigger,
  SelectValue,
} from "@/components/ui/select";
import type { TrendsData } from "../api";
import { formatDay, parseDay, SOURCE_NAMES } from "../figures";
import type { TrendsSearch } from "../searchParams";

export type ProjectLists = Pick<TrendsData, "projects" | "sessionsWithoutProjectName">;

const ALL_PROJECTS = "all";

const SOURCE_OPTIONS = [
  { value: "both", label: "Both" },
  { value: "claude", label: "Claude" },
  { value: "copilot", label: "Copilot" },
] as const;

const RANGE_OPTIONS = [
  { value: "4w", label: "4 weeks" },
  { value: "12w", label: "12 weeks" },
  { value: "all", label: "All" },
] as const;

const RANGE_STATUS: Record<TrendsSearch["range"], string> = {
  "4w": "Showing the last 4 complete weeks and this week.",
  "12w": "Showing the last 12 complete weeks and this week.",
  all: "Showing all stored weeks.",
};

/** Session counts are listed per source and never added up. */
const counts = (list: ProjectLists["sessionsWithoutProjectName"]) =>
  list.map(({ source, sessions }) => `${SOURCE_NAMES[source]} ${sessions}`).join(", ");

const projectLabels = (projects: ProjectLists["projects"]) => {
  const names = projects.map((project) => project.name);
  const withYear = new Set(projects.map((project) => parseDay(project.from).year)).size > 1;
  return projects.map((project) => {
    const label = `${project.name} (${counts(project.sessions)})`;
    const shared = names.indexOf(project.name) !== names.lastIndexOf(project.name);
    return { id: project.id, label: shared ? `${label}, from ${formatDay(parseDay(project.from), withYear)}` : label };
  });
};

export const TrendsFilters = ({
  search,
  onSearchChange,
  lists,
}: {
  search: TrendsSearch;
  onSearchChange: (search: TrendsSearch) => void;
  lists: ProjectLists;
}) => {
  const options = projectLabels(lists.projects);
  // A project in the URL whose last transcript is gone, or under a new project key, stays selected: the API still
  // gives its figures.
  if (search.project && !options.some((option) => option.id === search.project)) {
    options.push({ id: search.project, label: "Project without a name" });
  }

  return (
    <div className="space-y-1.5">
      <div className="flex flex-wrap items-center gap-3">
        <SegmentedControl
          aria-label="Source"
          value={search.source}
          onValueChange={(source) => onSearchChange({ ...search, source })}
          options={SOURCE_OPTIONS}
        />
        <Select
          value={search.project ?? ALL_PROJECTS}
          onValueChange={(value) => onSearchChange({ ...search, project: value === ALL_PROJECTS ? undefined : value })}
        >
          <SelectTrigger aria-label="Project" className="max-w-md">
            <SelectValue />
          </SelectTrigger>
          <SelectContent>
            <SelectItem value={ALL_PROJECTS}>All projects</SelectItem>
            {options.length > 0 && (
              <SelectGroup>
                <SelectLabel>Sessions in all stored history</SelectLabel>
                {options.map((option) => (
                  <SelectItem key={option.id} value={option.id}>
                    {option.label}
                  </SelectItem>
                ))}
              </SelectGroup>
            )}
          </SelectContent>
        </Select>
        <SegmentedControl
          aria-label="Range"
          value={search.range}
          onValueChange={(range) => onSearchChange({ ...search, range })}
          options={RANGE_OPTIONS}
        />
      </div>
      {lists.sessionsWithoutProjectName.length > 0 && (
        <p className="text-xs text-muted-foreground">
          {`Sessions without a known project name: ${counts(lists.sessionsWithoutProjectName)}. They count under All projects.`}
          {lists.projects.length > 0 && " Names come from transcripts on this computer and are not stored."}
        </p>
      )}
      <p role="status" className="sr-only">
        {RANGE_STATUS[search.range]}
      </p>
    </div>
  );
};
