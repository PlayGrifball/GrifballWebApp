import { ChartModules, createChartLoader } from './loadCharts';

describe('createChartLoader', () => {
  /** Stand-in modules: a core that records what it was given and made. */
  function fakeModules(made: unknown[]): ChartModules {
    const core = { use: () => undefined, init: (element: HTMLElement, theme: unknown, options: unknown) => { made.push(options); return {}; } };
    return [core, {}, {}, {}, {}] as unknown as ChartModules;
  }

  it('loads ECharts once, and makes SVG charts with it', async () => {
    const made: unknown[] = [];
    const load = jasmine.createSpy('load').and.resolveTo(fakeModules(made));
    const loader = createChartLoader(load);
    const engine = await loader();
    await loader();
    engine.init(document.createElement('div'));
    expect(load).toHaveBeenCalledTimes(1);
    expect(made).toEqual([{ renderer: 'svg' }]);
  });

  it('tries again after a load that failed', async () => {
    const load = jasmine.createSpy('load').and.returnValues(Promise.reject(new Error('chunk gone')), Promise.resolve(fakeModules([])));
    const loader = createChartLoader(load);
    await expectAsync(loader()).toBeRejectedWithError('chunk gone');
    await expectAsync(loader()).toBeResolved();
    expect(load).toHaveBeenCalledTimes(2);
  });
});
