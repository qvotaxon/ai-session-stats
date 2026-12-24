import { Link } from "@tanstack/react-router";

/** With a `hash`, the link jumps to that card of Settings. */
export const SettingsLink = ({ hash }: { hash?: string }) => (
  <Link to="/settings" hash={hash} className="text-brand underline-offset-4 hover:underline">
    Open Settings
  </Link>
);
