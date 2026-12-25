/**
 * How large the court is drawn, of the canvas: whole, and smaller (brought to the canvas's size by the display's last pass)
 * only where the graphics card cannot keep up. A stretch of a few seconds is judged at a time. Every value here is chosen:
 * at 75% the thin lights on the far towers were lost while the camera turned, for 2 frames a second more (measured at
 * 1920x1080 on a processor's own graphics).
 */
export const SCALES = [1, 0.85] as const;
/** Frames a second under which it is drawn smaller. */
const SLOW = 50;
/** How long a stretch judged is, and the longest a frame may take in it (a hidden tab), both in ms. */
const STRETCH = 3000, STALL = 1000;
/** The card's time for a frame over which it cannot hold 60 a second, and what the next larger picture must fit in, in ms. */
const TOO_LONG = 16, FITS = 15;
/** The card is what limits when it takes this much longer than the page. */
const OVER_PAGE = 1.2;
/** Stretches (half a minute) the larger picture must have fitted before it is tried again. */
const CALM = 10;

export function gameScale() {
  let level = 0, calm = 0, returned = false, stays = false;
  let from: number | null = null, last = 0, frames = 0, paged = 0, carded = 0, cards = 0;
  const pause = () => { from = null; };
  const lower = () => {
    level++;
    calm = 0;
    // It came back once and could not hold it: no more tries, rather than a picture that keeps changing
    stays = returned;
  };
  const judge = (fps: number, page: number, card: number) => {
    if (fps < SLOW && card > TOO_LONG && card > page * OVER_PAGE) {
      if (level < SCALES.length - 1) lower();
      return;
    }
    if (level === 0 || stays) return;
    // At worst its time goes with the pixels
    calm = card * (SCALES[level - 1] / SCALES[level]) ** 2 < FITS ? calm + 1 : 0;
    if (calm < CALM) return;
    level--;
    calm = 0;
    returned = true;
  };
  return {
    get value(): number { return SCALES[level]; },
    /** What is going on now says nothing of how fast it is drawn (something loading, a seek): the stretch starts anew. */
    pause,
    /** The card's time for one of the frames, in ms. */
    card(ms: number) {
      carded += ms;
      cards++;
    },
    /** A frame drawn at `now` (ms), the page busy with it for `page` ms. */
    frame(now: number, page: number) {
      if (from === null || now - last > STALL) {
        from = now;
        frames = paged = carded = cards = 0;
      } else {
        frames++;
        paged += page;
      }
      last = now;
      if (now - from < STRETCH) return;
      if (cards > 0) judge(frames * 1000 / (now - from), paged / frames, carded / cards);
      pause();
    },
  };
}

/** One frame in this many is timed. */
export const CARD_EVERY = 8;
interface TimerExtension { readonly TIME_ELAPSED_EXT: number, readonly GPU_DISJOINT_EXT: number }

/** Times the graphics card for a frame now and then, between `begin` and `end`, and tells of it some frames later. Null where the browser does not tell (then nothing is known of the card). */
export function cardTimer(gl: WebGL2RenderingContext | undefined, tell: (ms: number) => void) {
  const timer = gl?.getExtension?.('EXT_disjoint_timer_query_webgl2') as TimerExtension | null | undefined;
  const query = timer && gl?.createQuery();
  if (!gl || !timer || !query) return null;
  let turn = 0, running = false, waiting = false;
  const read = () => {
    if (!waiting || !gl.getQueryParameter(query, gl.QUERY_RESULT_AVAILABLE)) return;
    waiting = false;
    if (!gl.getParameter(timer.GPU_DISJOINT_EXT)) tell(gl.getQueryParameter(query, gl.QUERY_RESULT) / 1e6);
  };
  return {
    begin() {
      read();
      if (++turn % CARD_EVERY || waiting) return;
      gl.beginQuery(timer.TIME_ELAPSED_EXT, query);
      running = true;
    },
    end() {
      if (!running) return;
      gl.endQuery(timer.TIME_ELAPSED_EXT);
      running = false;
      waiting = true;
    },
    dispose() { gl.deleteQuery(query); },
  };
}
