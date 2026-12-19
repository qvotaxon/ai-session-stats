import { formatInteger } from "@/lib/format";

interface UsageCounts {
  directInvocations: number;
  activations: number;
  contractActivations: number;
  hookPathActivations: number;
}

const plural = (count: number, noun: string) => `${formatInteger(count)} ${noun}${count === 1 ? "" : "s"}`;

// Only starts read from the install path (without the version line) are inferred.
export const usageText = (version: UsageCounts): string => {
  const { activations, hookPathActivations: hookPath, directInvocations } = version;
  const parts: string[] = [];
  if (activations > 0 || directInvocations === 0) {
    const starts = plural(activations, "start");
    parts.push(
      hookPath === 0 ? starts : `${starts} (${hookPath === activations ? "" : `${formatInteger(hookPath)} `}inferred)`,
    );
  }
  if (directInvocations > 0) parts.push(plural(directInvocations, "skill call"));
  return parts.join(", ");
};
