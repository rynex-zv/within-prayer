import { createFileRoute, redirect } from "@tanstack/react-router";

/** Settings → Home screen moved onto Home itself (its Edit button); the old address opens Home in edit mode. */
export const Route = createFileRoute("/settings/home")({
  beforeLoad: () => {
    throw redirect({ to: "/", search: { edit: true }, replace: true });
  },
});
