import { loadScriptsAfterFirstPaint, scriptString } from './afterFirstPaint';

/** What the loader is run with in place of the browser's: its timers and frames, and its paint timing. */
interface Browser {
  frames: (() => void)[];
  timers: { run: () => void, ms: number }[];
  observers: { callback: (list: { getEntriesByName: (name: string) => unknown[] }, observer: { disconnect: () => void }) => void, options: unknown, disconnected: boolean }[];
  imported: string[];
}

/** Runs the loader the server writes for a page with `main-M.js`, in a stand-in browser that has paint timing or not. */
function runLoader(paintTiming: boolean): Browser {
  const html = `<html><head></head><body><app-root></app-root><script src="main-M.js" type="module"></script></body></html>`;
  const loader = /<script type="module">(.*)<\/script>/.exec(loadScriptsAfterFirstPaint(html))![1];
  const browser: Browser = { frames: [], timers: [], observers: [], imported: [] };
  class StandInObserver {
    static readonly supportedEntryTypes = paintTiming ? ['paint', 'navigation'] : ['navigation'];
    private readonly entry: Browser['observers'][number];
    constructor(callback: Browser['observers'][number]['callback']) {
      this.entry = { callback, options: null, disconnected: false };
      browser.observers.push(this.entry);
    }
    observe(options: unknown) { this.entry.options = options; }
    disconnect() { this.entry.disconnected = true; }
  }
  // eslint-disable-next-line sonarjs/code-eval -- runs the build's own loader script (made in this test) to see what it imports
  const run = new Function('requestAnimationFrame', 'setTimeout', 'PerformanceObserver', 'document', 'URL', 'importer',
    loader.replaceAll('import(', 'importer('));
  // eslint-disable-next-line sonarjs/code-eval -- the same loader, run with stand-ins for the browser's functions
  run((f: () => void) => browser.frames.push(f), (f: () => void, ms = 0) => browser.timers.push({ run: f, ms }), StandInObserver,
    { baseURI: 'https://grifball.xyz/' }, URL, (url: string) => { browser.imported.push(url); return Promise.resolve(); });
  return browser;
}

/** The frames drawn and the timeouts due within `ms`, as the browser would run them. */
function runFor(browser: Browser, ms: number): void {
  for (;;) {
    const frame = browser.frames.shift();
    if (frame) {
      frame();
      continue;
    }
    const due = browser.timers.findIndex(timer => timer.ms <= ms);
    if (due < 0)
      return;
    browser.timers.splice(due, 1)[0].run();
  }
}

/** The paint timing entries the browser reports, by name. */
function paint(browser: Browser, ...names: string[]): void {
  for (const observer of browser.observers.filter(o => !o.disconnected))
    observer.callback({ getEntriesByName: name => names.filter(n => n === name) }, { disconnect: () => observer.disconnected = true });
}

describe('loadScriptsAfterFirstPaint', () => {
  const page = (head: string, body: string) => `<html><head>${head}</head><body><app-root></app-root>${body}</body></html>`;

  it('drops the modulepreload hints and loads the module scripts after the first paint, in order', () => {
    const html = page(
      '<link rel="modulepreload" href="chunk-A.js">\n<link rel="modulepreload" href="chunk-B.js">',
      '<script src="polyfills-P.js" type="module"></script><script src="main-M.js" type="module"></script>',
    );
    const out = loadScriptsAfterFirstPaint(html);
    expect(out).not.toContain('modulepreload');
    expect(out).not.toContain('<script src=');
    expect(out.match(/<script type="module">/g)!).toHaveSize(1);
    const loader = out.slice(out.indexOf('<script type="module">'));
    expect(loader.indexOf('"polyfills-P.js"')).toBeLessThan(loader.indexOf('"main-M.js"'));
  });

  it('leaves a page without module scripts as it is', () => {
    const html = page('<link rel="modulepreload" href="chunk-A.js">', '<script>window.x = 1;</script>');
    expect(loadScriptsAfterFirstPaint(html)).toBe(html);
  });

  // The frame before the paint is not enough: the paint itself comes some milliseconds later, and a script loaded by
  // then (on a fast connection) was waited for by it, as far as the page's LCP is measured
  it('starts once the browser reports the first contentful paint, not at the frame before it', () => {
    const browser = runLoader(true);
    expect(browser.observers.map(o => o.options)).toEqual([{ type: 'paint', buffered: true }]);

    runFor(browser, 0);
    paint(browser, 'first-paint');
    expect(browser.imported).toEqual([]);

    paint(browser, 'first-paint', 'first-contentful-paint');
    expect(browser.imported).toEqual(['https://grifball.xyz/main-M.js']);
    expect(browser.observers[0].disconnected).toBeTrue();
  });

  it('starts after the next frame in a browser without paint timing', () => {
    const browser = runLoader(false);
    expect(browser.observers).toEqual([]);

    runFor(browser, 0);
    expect(browser.imported).toEqual(['https://grifball.xyz/main-M.js']);
  });

  it('starts after a second when nothing is painted (a tab opened in the background)', () => {
    const browser = runLoader(true);

    runFor(browser, 1000);
    expect(browser.imported).toEqual(['https://grifball.xyz/main-M.js']);
  });

  it('imports each script once, however many times the loader is started', () => {
    for (const paintTiming of [true, false]) {
      const browser = runLoader(paintTiming);
      paint(browser, 'first-contentful-paint');
      runFor(browser, 1000);
      paint(browser, 'first-contentful-paint');
      expect(browser.imported).withContext(`paint timing: ${paintTiming}`).toEqual(['https://grifball.xyz/main-M.js']);
    }
  });
});

describe('scriptString', () => {
  it('is the JSON string of a script path', () => {
    expect(scriptString('chunk-AB12.js')).toBe('"chunk-AB12.js"');
  });

  it('cannot end the inline script or the string it is in', () => {
    const quoted = scriptString('a</script><script>alert(1)// "');
    expect(quoted).not.toContain('<');
    expect(quoted).not.toContain('>');
    expect(quoted).not.toContain(' ');
    // Still the same string to JavaScript
    expect(JSON.parse(quoted)).toBe('a</script><script>alert(1)// "');
  });
});
