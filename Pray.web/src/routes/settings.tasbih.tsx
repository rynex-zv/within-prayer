import { createFileRoute, redirect } from "@tanstack/react-router";

/** Settings → Tasbih moved to the Edit button on the Tasbih page; the old address leads there, same control names. */
export const Route = createFileRoute("/settings/tasbih")({
  beforeLoad: () => {
    throw redirect({ to: "/tasbih/edit", replace: true });
  },
});
