/** How near the screen a chart is when it starts to load and draw, so it is there by the time it is scrolled to. */
export const CHART_NEAR_SCREEN = '200px 0px';

/** The nearest box around `element` that scrolls up and down (the site's content: mat-sidenav-content), or null for the page. */
export function scrollingBox(element: Element): Element | null {
  for (let box = element.parentElement; box && box !== document.body; box = box.parentElement)
    if (['auto', 'scroll'].includes(getComputedStyle(box).overflowY)) return box;
  return null;
}

/**
 * Calls `near` once, when `element` comes within {@link CHART_NEAR_SCREEN} of the screen, until `signal` is aborted.
 * An IntersectionObserver's rootMargin widens only the screen, not the boxes that scroll between it and the element,
 * which clip the element as it nears; the site scrolls in such a box. So it widens those too (scrollMargin), or, in a
 * browser without scrollMargin, watches the element within its nearest scroll box, widened (the site's box fills the
 * screen below the header).
 */
export function whenNearScreen(element: Element, near: () => void, signal: AbortSignal,
  scrollMargin = 'scrollMargin' in IntersectionObserver.prototype): void {
  if (signal.aborted) return;
  const options: IntersectionObserverInit & { scrollMargin?: string } = scrollMargin
    ? { rootMargin: CHART_NEAR_SCREEN, scrollMargin: CHART_NEAR_SCREEN }
    : { root: scrollingBox(element), rootMargin: CHART_NEAR_SCREEN };
  const observer = new IntersectionObserver(entries => {
    if (!entries.some(entry => entry.isIntersecting)) return;
    observer.disconnect();
    near();
  }, options);
  observer.observe(element);
  signal.addEventListener('abort', () => observer.disconnect(), { once: true });
}
