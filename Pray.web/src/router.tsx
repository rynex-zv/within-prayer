import { QueryClient } from "@tanstack/react-query";
import { createHashHistory, createRouter, type LocationRewrite } from "@tanstack/react-router";
import { routeTree } from "./routeTree.gen";

const shouldUseHashHistory = () =>
  import.meta.env.MODE === "phone" ||
  (typeof window !== "undefined" &&
    (window.location.protocol === "file:" || window.location.hostname === "app.prayadfree.local" || Boolean(window.mauiWebber)));

export const getRouter = (rewrite?: LocationRewrite) => {
  const queryClient = new QueryClient();

  const router = createRouter({
    routeTree,
    rewrite,
    context: { queryClient },
    history: shouldUseHashHistory() ? createHashHistory() : undefined,
    scrollRestoration: true,
    defaultPreloadStaleTime: 0,
  });

  return router;
};
