import { captureTokenFromFragment } from "./infrastructure/api/apiToken";

// Imported first in main.tsx: the router reads the location when routes.tsx is evaluated, so the fragment must be
// gone by then.
captureTokenFromFragment();
