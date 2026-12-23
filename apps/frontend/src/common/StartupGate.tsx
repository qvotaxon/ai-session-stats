import { useQuery } from "@tanstack/react-query";
import { OctagonAlert } from "lucide-react";
import type { PropsWithChildren } from "react";
import { z } from "zod";
import { Loader } from "@/common/Loader";
import { QueryErrorAlert } from "@/common/QueryErrorAlert";
import { Alert, AlertDescription, AlertTitle } from "@/components/ui/alert";

const refusedSchema = z.object({
  option: z.enum(["ClaudeRoot", "CopilotRoot", "ClaudeConfigDir", "CopilotHome", "CLAUDE_CONFIG_DIR", "COPILOT_HOME"]),
  reason: z.enum(["not-fully-qualified", "not-local", "outside-profile", "other-owner", "owner-unknown"]),
});

const startupSchema = z.object({
  status: z.enum(["starting", "ready", "failed", "configuration-error"]),
  refused: z.array(refusedSchema).optional(),
});

type Refused = z.infer<typeof refusedSchema>;

const reasonText: Record<Refused["reason"], string> = {
  "outside-profile": "it must be a folder inside your own user profile.",
  "other-owner": "it is a folder that another Windows account owns.",
  "owner-unknown": "the owner of the folder could not be read.",
  "not-local": "it is not on a local drive, or it could not be checked.",
  "not-fully-qualified": "it is not a full folder path.",
};

const isVariable = (item: Refused) => item.option === "CLAUDE_CONFIG_DIR" || item.option === "COPILOT_HOME";

const restartSteps =
  "Then choose Restart server in the tray icon menu, then Open dashboard. If the tray icon is not there, start Session Insights from the Start Menu.";

const ConfigurationError = ({ refused }: { refused: Refused[] }) => (
  <Alert variant="destructive" className="max-w-xl">
    <OctagonAlert aria-hidden />
    <AlertTitle>Session Insights did not start</AlertTitle>
    <AlertDescription>
      {refused.map((item) => (
        <p key={item.option}>
          {isVariable(item)
            ? `The environment variable ${item.option} is not used: `
            : `The setting SessionInsights:${item.option} is not used: `}
          {reasonText[item.reason]}
        </p>
      ))}
      {refused.some((item) => !isVariable(item)) && <p>Change or remove the setting. {restartSteps}</p>}
      {refused.some(isVariable) && (
        <p>
          Change or remove the environment variable in your Windows user or system environment variables. {restartSteps}
        </p>
      )}
    </AlertDescription>
  </Alert>
);

export const StartupGate = ({ children }: PropsWithChildren) => {
  const query = useQuery({
    queryKey: ["startup"],
    queryFn: async ({ signal }) => {
      const response = await fetch("/startup", { signal, cache: "no-store" });
      if (!response.ok) throw new Error("Could not check whether Session Insights is ready.");
      return startupSchema.parse(await response.json());
    },
    refetchInterval: (query) =>
      query.state.data?.status === "ready" || query.state.data?.status === "configuration-error" ? false : 1000,
    retry: false,
  });

  if (query.data?.status === "ready") return children;

  return (
    <main className="relative grid min-h-screen place-items-center p-6">
      {query.data?.status === "configuration-error" ? (
        <ConfigurationError refused={query.data.refused ?? []} />
      ) : query.isError ? (
        <QueryErrorAlert
          title="Waiting for Session Insights"
          error={query.error}
          onRetry={() => void query.refetch()}
        />
      ) : (
        <div role="status" className="space-y-4 text-center">
          <div className="relative h-16">
            <Loader />
          </div>
          <h1 className="text-xl font-semibold">Starting Session Insights</h1>
          <p className="text-muted-foreground">
            {query.data?.status === "failed"
              ? "Initialization failed. Retrying automatically. Check the application logs if this continues."
              : "Preparing your local sessions. The dashboard will open automatically."}
          </p>
        </div>
      )}
    </main>
  );
};
