/** How near the screen a chart is when it starts to load and draw, so it is there by the time it is scrolled to. */
export const CHART_NEAR_SCREEN = '200px 0px';

/** The nearest box around `element` that scrolls up and down (the site's content: mat-sidenav-content), or null for the page. */
export function scrollingBox(element: Element): Element | null {
  for (let box = element.parentElement; box && box !== document.body; box = box.parentElement)
    if (['auto', 'scroll'].includes(getComputedStyle(box).overflowY)) return box;
  return null;
}

/**
 * Calls `near` once, when `element` is on the screen, or, from the visitor's first scroll (of the page or any box in
 * it), within {@link CHART_NEAR_SCREEN} of it; until `signal` is aborted. Not before the first scroll: a chart just
 * below the first screen would load ECharts with the page, the cost lazy loading saves; from the first scroll, it starts
 * loading before it is reached.
 * An IntersectionObserver's rootMargin widens only the screen, not the boxes that scroll between it and the element,
 * which clip the element as it nears; the site scrolls in such a box. So it widens those too (scrollMargin), or, in a
 * browser without scrollMargin, watches the element within its nearest scroll box, widened (the site's box fills the
 * screen below the header).
 */
export function whenNearScreen(element: Element, near: () => void, signal: AbortSignal,
  scrollMargin = 'scrollMargin' in IntersectionObserver.prototype): void {
  if (signal.aborted) return;
  const done = new AbortController();
  signal.addEventListener('abort', () => done.abort(), { once: true, signal: done.signal });
  const watch = (margin: string) => {
    const options: IntersectionObserverInit & { scrollMargin?: string } = scrollMargin
      ? { rootMargin: margin, scrollMargin: margin }
      : { root: scrollingBox(element), rootMargin: margin };
    const observer = new IntersectionObserver(entries => {
      if (!entries.some(entry => entry.isIntersecting)) return;
      done.abort();
      near();
    }, options);
    observer.observe(element);
    done.signal.addEventListener('abort', () => observer.disconnect(), { once: true });
    return observer;
  };
  const onScreen = watch('0px');
  // Scroll events don't bubble; on the way down (capture) the document sees every box's
  document.addEventListener('scroll', () => {
    onScreen.disconnect();
    watch(CHART_NEAR_SCREEN);
  }, { capture: true, once: true, passive: true, signal: done.signal });
}
