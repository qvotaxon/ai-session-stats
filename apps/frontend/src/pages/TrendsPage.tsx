import { useNavigate, useSearch } from "@tanstack/react-router";
import { TrendsView } from "@/features/trends/components/TrendsView";
import type { TrendsSearch } from "@/features/trends/searchParams";

/** Connects the Trends view to the URL, so that Back returns to the previous filters. */
const TrendsPage = () => {
  const search = useSearch({ from: "/trends" });
  const navigate = useNavigate();
  const change = (next: TrendsSearch) => void navigate({ to: "/trends", search: next });

  return <TrendsView search={search} onSearchChange={change} />;
};

export default TrendsPage;
