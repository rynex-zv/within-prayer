import { createFileRoute, redirect } from "@tanstack/react-router";

/** Old address of the adhan-screen adhkar editor, now Settings → adhkar. */
export const Route = createFileRoute("/settings/alarms")({
  beforeLoad: () => {
    throw redirect({ to: "/settings/adhkar", replace: true });
  },
});
