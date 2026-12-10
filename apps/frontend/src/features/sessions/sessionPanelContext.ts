import { createContext, useContext } from "react";

interface SessionPanelContextValue {
  /** Closes the detail panel and returns focus to the row that was open. */
  close: () => void;
}

export const SessionPanelContext = createContext<SessionPanelContextValue>({ close: () => undefined });

export const useSessionPanel = () => useContext(SessionPanelContext);
