import { createFileRoute, redirect } from "@tanstack/react-router";

/** Settings → Permissions is part of Alerts & system now; the old address leads there, same control names. */
export const Route = createFileRoute("/settings/permissions")({
  beforeLoad: () => {
    throw redirect({ to: "/settings/alerts", replace: true });
  },
});
