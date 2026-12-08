/**
 * A page can take the phone's back button first (for example to go to its previous step). The handler returns true
 * when it used the press; false lets the app go back a page, or close when there is nowhere to go.
 */
let pageBack: (() => boolean) | null = null;

export function setPageBack(handler: (() => boolean) | null): void {
  pageBack = handler;
}

export function runPageBack(): boolean {
  return pageBack?.() === true;
}
