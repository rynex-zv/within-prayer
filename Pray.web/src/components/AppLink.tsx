import type { AnchorHTMLAttributes, KeyboardEvent, MouseEvent } from "react";
import { useRouter } from "@tanstack/react-router";
import { nativeBackendReady, platformIntents } from "@/client/applicationClient";

/**
 * In-app navigation without an address on the element. A real `<a href>` makes the browser show the target URL
 * in the corner on hover, and on phones a long press offers to open or copy it: never in this app. The element
 * keeps link semantics (role, Tab, Enter) and the router does the navigation. Use this instead of the router's
 * Link everywhere; scripts/check-no-href-links.mjs fails the build on an `href` or a router Link in src.
 */
export type AppLinkProps = Omit<AnchorHTMLAttributes<HTMLAnchorElement>, "href"> & {
  to: string;
  search?: Record<string, unknown>;
  resetScroll?: boolean;
  replace?: boolean;
};

export function AppLink({ to, search, resetScroll, replace, onClick, onKeyDown, className, ...rest }: AppLinkProps) {
  const router = useRouter();
  const go = () => {
    void router.navigate({ to, search, resetScroll, replace } as Parameters<typeof router.navigate>[0]);
  };
  return (
    <a
      role="link"
      tabIndex={0}
      {...rest}
      className={className ? `cursor-pointer ${className}` : "cursor-pointer"}
      onClick={(event: MouseEvent<HTMLAnchorElement>) => {
        onClick?.(event);
        if (!event.defaultPrevented) go();
      }}
      onKeyDown={(event: KeyboardEvent<HTMLAnchorElement>) => {
        onKeyDown?.(event);
        if (event.defaultPrevented || event.key !== "Enter") return;
        event.preventDefault();
        go();
      }}
    />
  );
}

/** Opens an outside page (or mail) without exposing it on hover: the native app's opener, else a browser tab. */
export function openOutside(url: string): void {
  if (nativeBackendReady()) { void platformIntents.openUrl(url); return; }
  if (url.startsWith("mailto:")) { window.location.href = url; return; }
  window.open(url, "_blank", "noopener,noreferrer");
}
