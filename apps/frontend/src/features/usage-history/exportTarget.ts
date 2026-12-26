import { saveBlob } from "@/lib/download";

/** Chromium's save picker, which the DOM types do not hold. */
type SaveFilePicker = (options: {
  suggestedName: string;
  types: { description: string; accept: Record<string, string[]> }[];
}) => Promise<FileSystemFileHandle>;

export interface ExportTarget {
  /** The user chose a file, which can be left empty when the copy is not made. */
  chosen: boolean;
  save: (blob: Blob) => Promise<void>;
}

/** The name the server gives the download: the local date (docs/api-contract.md). */
const exportFileName = (today: Date): string => {
  const two = (part: number) => String(part).padStart(2, "0");
  return `usage-history-export-${today.getFullYear()}-${two(today.getMonth() + 1)}-${two(today.getDate())}.json`;
};

const writeTo = async (file: FileSystemFileHandle, blob: Blob): Promise<void> => {
  const writable = await file.createWritable();
  try {
    await writable.write(blob);
    await writable.close();
  } catch (error) {
    await writable.abort().catch(() => {});
    throw error;
  }
};

/**
 * Where the copy goes, asked before it is fetched: the picker needs the click that asked for it. Without a picker it is
 * downloaded. `null` when the user closed the picker.
 */
export const chooseExportTarget = async (): Promise<ExportTarget | null> => {
  const name = exportFileName(new Date());
  const { showSaveFilePicker } = window as { showSaveFilePicker?: SaveFilePicker };
  if (!showSaveFilePicker) return { chosen: false, save: async (blob) => saveBlob(blob, name) };

  try {
    const file = await showSaveFilePicker({
      suggestedName: name,
      types: [{ description: "JSON", accept: { "application/json": [".json"] } }],
    });
    return { chosen: true, save: (blob) => writeTo(file, blob) };
  } catch (error) {
    if (error instanceof DOMException && error.name === "AbortError") return null;
    throw error;
  }
};
