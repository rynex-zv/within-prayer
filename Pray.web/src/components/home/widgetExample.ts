import { createContext, useContext } from "react";

/**
 * True inside the widget library's examples. Widgets whose own data is still empty (e.g. qada before anything is
 * added) show sample content there, so the example shows what the widget looks like instead of an empty state.
 */
export const WidgetExampleContext = createContext(false);

export function useWidgetExample() {
  return useContext(WidgetExampleContext);
}
