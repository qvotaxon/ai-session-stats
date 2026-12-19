interface EvidenceCounts {
  directInvocations: number;
  activations: number;
  contractActivations: number;
  hookPathActivations: number;
}

const plural = (count: number, noun: string) => `${count} ${noun}${count === 1 ? "" : "s"}`;

// Only hook-path evidence (the install path, without the version line) is indirect.
export const evidenceRecordsText = (version: EvidenceCounts): string => {
  if (version.activations === 0) return `${version.directInvocations} direct invocation records`;
  const { contractActivations: contract, hookPathActivations: hookPath } = version;
  const total = plural(version.activations, "activation");
  if (contract === 0 && hookPath === 0) return total;
  if (hookPath === 0) return `${total} from the version line`;
  if (contract === 0) return `${total} from the install path (indirect)`;
  return `${total}: ${contract} from the version line, ${hookPath} from the install path (indirect)`;
};
