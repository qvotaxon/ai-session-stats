import { useMemo, useState, type PropsWithChildren } from "react";
import { UpdateRestartContext } from "./updateRestartContext";

export const UpdateRestartProvider = ({ children }: PropsWithChildren) => {
  const [waiting, setWaiting] = useState(false);
  const value = useMemo(() => ({ waiting, setWaiting }), [waiting]);
  return <UpdateRestartContext.Provider value={value}>{children}</UpdateRestartContext.Provider>;
};
