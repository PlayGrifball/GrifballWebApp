// Temporary diagnostics: which specs are slow, where the main thread stalls, and what the WebGL contexts do.
const t0 = performance.now();
const at = () => `${((performance.now() - t0) / 1000).toFixed(2)}s`;
let current = '(between specs)';
let started = 0;
let created = 0;
let lost = 0;
const live = new Set<WebGLRenderingContext | WebGL2RenderingContext>();

const getContext = HTMLCanvasElement.prototype.getContext;
HTMLCanvasElement.prototype.getContext = function (this: HTMLCanvasElement, type: string, ...rest: unknown[]) {
  const before = performance.now();
  const context = (getContext as (...a: unknown[]) => RenderingContext | null).call(this, type, ...rest);
  if ((type === 'webgl' || type === 'webgl2') && context && !live.has(context as WebGL2RenderingContext)) {
    created++;
    live.add(context as WebGL2RenderingContext);
    const took = performance.now() - before;
    console.log(`[stall-report] ${at()} webgl context #${created} made in ${took.toFixed(0)}ms, ${live.size} not yet lost, in: ${current}`);
    this.addEventListener('webglcontextlost', () => {
      lost++;
      live.delete(context as WebGL2RenderingContext);
      console.log(`[stall-report] ${at()} webgl context lost (${lost} lost, ${live.size} left) in: ${current}`);
    });
  }
  return context;
} as typeof HTMLCanvasElement.prototype.getContext;

new PerformanceObserver(list => {
  for (const entry of list.getEntries())
    if (entry.duration >= 300) console.log(`[stall-report] ${at()} long task ${entry.duration.toFixed(0)}ms (started ${((entry.startTime - t0) / 1000).toFixed(2)}s) in: ${current}`);
}).observe({ type: 'longtask', buffered: true });

jasmine.getEnv().addReporter({
  specStarted: spec => { current = spec.fullName; started = performance.now(); },
  specDone: spec => {
    const took = performance.now() - started;
    if (took >= 300) console.log(`[stall-report] ${at()} slow spec ${took.toFixed(0)}ms: ${spec.fullName}`);
    current = `(after) ${spec.fullName}`;
  },
  jasmineDone: () => console.log(`[stall-report] ${at()} done: ${created} webgl contexts made, ${lost} lost`),
});

describe('stall report', () => {
  it('is installed', () => { expect(created).toBeGreaterThanOrEqual(0); });
});
