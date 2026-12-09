import { createFileRoute, redirect } from "@tanstack/react-router";

/** Old address of the adhan-screen adhkar editor, now in Settings. */
export const Route = createFileRoute("/alarm_/adhkar")({
  beforeLoad: () => {
    throw redirect({ to: "/settings/adhkar", replace: true });
  },
});
