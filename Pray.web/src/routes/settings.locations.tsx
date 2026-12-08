import { createFileRoute, redirect } from "@tanstack/react-router";

/**
 * Settings → Locations moved to the place name on Today (a sheet). The old address keeps working: it opens Today with
 * the sheet open, with the same `locations:*` control names.
 */
export const Route = createFileRoute("/settings/locations")({
  beforeLoad: () => {
    throw redirect({ to: "/", search: { location: true }, replace: true });
  },
});
