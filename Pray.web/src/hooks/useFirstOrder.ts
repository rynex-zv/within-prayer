import { useRef } from "react";

/**
 * The order of a list, decided the first time it has items and kept after that: granting a permission must not make
 * the list jump under the user's finger. Items that appear later go last, in the order they arrive.
 */
export function useFirstOrder<T>(items: T[], key: (item: T) => string, firstSort: (x: T, y: T) => number): T[] {
  const order = useRef<string[] | null>(null);
  if (!order.current && items.length > 0) {
    order.current = items.slice().sort(firstSort).map(key);
  }
  const known = order.current ?? [];
  const rank = (item: T) => {
    const index = known.indexOf(key(item));
    return index < 0 ? known.length : index;
  };
  return items.slice().sort((x, y) => rank(x) - rank(y));
}
