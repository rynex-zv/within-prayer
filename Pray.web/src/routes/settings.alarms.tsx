import { createFileRoute, redirect } from "@tanstack/react-router";

/** Settings → adhan-screen adhkar moved next to the adhan screen; the old address leads there, same control names. */
export const Route = createFileRoute("/settings/alarms")({
  beforeLoad: () => {
    throw redirect({ to: "/alarm/adhkar", replace: true });
  },
});
