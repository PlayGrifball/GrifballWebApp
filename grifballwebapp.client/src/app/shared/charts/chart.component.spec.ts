import { ComponentFixture, TestBed } from '@angular/core/testing';
import type { ECharts } from 'echarts/core';
import { ChartComponent, ChartOption } from './chart.component';
import { CHART_ENGINE, ChartEngine, loadCharts } from './loadCharts';

describe('ChartComponent', () => {
  const bars: ChartOption = colors => ({
    xAxis: { type: 'category', data: ['A', 'B'] },
    yAxis: { type: 'value' },
    series: [{ type: 'bar', data: [3, 5], itemStyle: { color: colors.accent } }],
  });

  const svg = (f: ComponentFixture<ChartComponent>) => (f.nativeElement as HTMLElement).querySelector('svg');

  const scrollBoxes: HTMLElement[] = [];

  /**
   * A chart on the page: at its top, `below` it (under three screens of margin), or in a 200 px box that scrolls on its
   * own, as the site's content does in mat-sidenav-content, `inScrollBox` 150 px under the box's bottom edge.
   */
  function create(engine: () => Promise<ChartEngine> = loadCharts, where: 'top' | 'below' | 'inScrollBox' = 'top'): ComponentFixture<ChartComponent> {
    TestBed.configureTestingModule({ providers: [{ provide: CHART_ENGINE, useValue: engine }] });
    const fixture = TestBed.createComponent(ChartComponent);
    fixture.componentRef.setInput('option', bars);
    fixture.componentRef.setInput('label', 'Goals by player');
    fixture.componentRef.setInput('height', '200px');
    const host = fixture.nativeElement as HTMLElement;
    if (where === 'below') host.style.marginTop = '300vh';
    if (where === 'inScrollBox') {
      const box = document.createElement('div');
      box.style.cssText = 'height: 200px; overflow: auto;';
      host.style.cssText = 'margin-top: 350px; margin-bottom: 1000px;';
      box.appendChild(host);
      document.body.prepend(box);
      scrollBoxes.push(box);
    } else {
      document.body.appendChild(host);
    }
    fixture.detectChanges();
    return fixture;
  }
  /** Waits until the chart shows what `shows` looks for (ECharts loads and draws after the first render), up to two seconds. */
  async function drawn(fixture: ComponentFixture<ChartComponent>, shows: (svg: SVGElement) => boolean = () => true): Promise<void> {
    for (let i = 0; i < 100; i++) {
      await fixture.whenStable();
      fixture.detectChanges();
      const drawing = svg(fixture);
      if (drawing && shows(drawing)) return;
      await new Promise(resolve => setTimeout(resolve, 20));
    }
    fail('the chart was not drawn as expected');
  }

  afterEach(async () => {
    scrollBoxes.splice(0).forEach(box => box.remove());
    window.scrollTo(0, 0);
    document.documentElement.style.removeProperty('--hud-accent');
    delete document.documentElement.dataset['themeEra'];
    // That scroll's event, if any, before the next test's chart watches for one
    for (let i = 0; i < 2; i++) await new Promise(resolve => requestAnimationFrame(resolve));
  });

  /** Waits for the chart's data-chart to be `state` (ECharts draws and animates on its own clock), up to five seconds. */
  async function drawnState(fixture: ComponentFixture<ChartComponent>, state: string): Promise<void> {
    for (let i = 0; i < 250 && (fixture.nativeElement as HTMLElement).dataset['chart'] !== state; i++) {
      await new Promise(resolve => setTimeout(resolve, 20));
      fixture.detectChanges();
    }
    expect((fixture.nativeElement as HTMLElement).dataset['chart']).toBe(state);
  }

  it('is one image to screen readers, named by its label, in a box of its height before it is drawn', () => {
    const fixture = create(() => new Promise(() => undefined));
    const host = fixture.nativeElement as HTMLElement;
    expect(host.getAttribute('role')).toBe('img');
    expect(host.getAttribute('aria-label')).toBe('Goals by player');
    expect(host.dataset['chart']).toBe('waiting');
    expect((host.querySelector('.chart__box') as HTMLElement).style.height).toBe('200px');
    expect(svg(fixture)).toBeNull();
  });

  it('draws the chart in SVG, in the theme\'s accent', async () => {
    const fixture = create();
    const accent = getComputedStyle(document.documentElement).getPropertyValue('--hud-accent').trim() || '#E8922D';
    await drawn(fixture, drawing => drawing.innerHTML.toLowerCase().includes(`fill="${accent.toLowerCase()}"`));
    expect(svg(fixture)!.innerHTML.toLowerCase()).toContain(`fill="${accent.toLowerCase()}"`);
    // Drawn, once its animation is done: what the e2e tests wait for
    await drawnState(fixture, 'drawn');
  });

  it('loads ECharts and draws only once it is near the screen, in its box of its height until then', async () => {
    let loads = 0;
    const fixture = create(() => { loads++; return loadCharts(); }, 'below');
    const host = fixture.nativeElement as HTMLElement;
    // Some frames for the browser to say the chart is out of view
    for (let i = 0; i < 5; i++) await new Promise(resolve => requestAnimationFrame(resolve));
    fixture.detectChanges();
    expect(loads).toBe(0);
    expect(host.dataset['chart']).toBe('waiting');
    expect(svg(fixture)).toBeNull();
    expect((host.querySelector('.chart__box') as HTMLElement).getBoundingClientRect().height).toBe(200);

    host.scrollIntoView();
    await drawn(fixture);
    expect(loads).toBe(1);
    await drawnState(fixture, 'drawn');
  });

  it('starts loading 200 px before it is on screen in a box that scrolls on its own, as the site\'s content does, once the visitor scrolls', async () => {
    let loads = 0;
    const fixture = create(() => { loads++; return loadCharts(); }, 'inScrollBox');
    const host = fixture.nativeElement as HTMLElement;
    // 150 px under its box's bottom edge: not loaded with the page
    for (let i = 0; i < 5; i++) await new Promise(resolve => requestAnimationFrame(resolve));
    expect(loads).toBe(0);
    // Scrolled 10 px: still 140 px off the screen, and loading
    host.parentElement!.scrollTop = 10;
    await drawn(fixture);
    expect(loads).toBe(1);
    expect(host.getBoundingClientRect().top).toBeGreaterThan(host.parentElement!.getBoundingClientRect().bottom);
  });

  it('draws at once and without its animation when the page is printed before it was scrolled to', async () => {
    const real = await loadCharts();
    const options: unknown[] = [];
    const fixture = create(async () => ({
      init: element => {
        const chart = real.init(element);
        const setOption = chart.setOption.bind(chart) as (option: unknown, ...rest: unknown[]) => void;
        (chart as unknown as { setOption: typeof setOption }).setOption = (option, ...rest) => { options.push(option); setOption(option, ...rest); };
        return chart;
      },
    }), 'below');
    for (let i = 0; i < 5; i++) await new Promise(resolve => requestAnimationFrame(resolve));
    expect((fixture.nativeElement as HTMLElement).dataset['chart']).toBe('waiting');

    window.dispatchEvent(new Event('beforeprint'));
    // Microtasks only, no task or frame: what runs before the browser lays the page out to print it
    for (let i = 0; i < 10; i++) await Promise.resolve();
    expect(svg(fixture)?.textContent).toContain('B');
    expect(options[0]).toEqual(jasmine.objectContaining({ animation: false }));
    await drawnState(fixture, 'drawn');
  });

  it('starts loading when the page is printed before ECharts was ever loaded, once', async () => {
    let loads = 0;
    const fixture = create(() => { loads++; return loadCharts(); }, 'below');
    for (let i = 0; i < 5; i++) await new Promise(resolve => requestAnimationFrame(resolve));
    expect(loads).toBe(0);
    window.dispatchEvent(new Event('beforeprint'));
    window.dispatchEvent(new Event('beforeprint'));
    expect(loads).toBe(1);
    await drawnState(fixture, 'drawn');
    // Scrolled to after it: not loaded again
    (fixture.nativeElement as HTMLElement).scrollIntoView();
    for (let i = 0; i < 5; i++) await new Promise(resolve => requestAnimationFrame(resolve));
    expect(loads).toBe(1);
  });

  it('draws again in the new theme when the page\'s theme changes', async () => {
    const fixture = create();
    await drawn(fixture);
    document.documentElement.style.setProperty('--hud-accent', '#7CCBFF');
    await drawn(fixture, drawing => drawing.innerHTML.toLowerCase().includes('fill="#7ccbff"'));
    expect(svg(fixture)!.innerHTML.toLowerCase()).toContain('fill="#7ccbff"');
  });

  it('draws again when its option changes', async () => {
    const fixture = create();
    await drawn(fixture);
    fixture.componentRef.setInput('option', ((colors) => ({ ...bars(colors), xAxis: { type: 'category', data: ['Zed', 'Yan'] } })) as ChartOption);
    await drawn(fixture, drawing => drawing.textContent!.includes('Zed'));
    expect(svg(fixture)!.textContent).toContain('Zed');
  });

  it('says which data point was clicked', async () => {
    let chart: ECharts | undefined;
    const fixture = create(async () => {
      const real = await loadCharts();
      return { init: element => (chart = real.init(element)) };
    });
    const clicks: unknown[] = [];
    fixture.componentInstance.pointClick.subscribe(click => clicks.push(click));
    await drawn(fixture);
    // ECharts' own event, as a click on the second bar sends it
    (chart as unknown as { trigger(name: string, params: unknown): void }).trigger('click', { seriesName: 'series0', name: 'B', dataIndex: 1, value: 5 });
    expect(clicks).toEqual([{ seriesName: 'series0', name: 'B', dataIndex: 1, value: 5 }]);
  });

  it('says so in its box when ECharts can\'t be loaded', async () => {
    const fixture = create(() => Promise.reject(new Error('chunk gone')));
    await drawnState(fixture, 'failed');
    expect((fixture.nativeElement as HTMLElement).querySelector('.chart__failed')!.textContent).toContain('The chart couldn\'t load.');
    expect(svg(fixture)).toBeNull();
  });

  it('lets go of the chart when it is destroyed, even before ECharts has loaded', async () => {
    let release: ((engine: ChartEngine) => void) | undefined;
    let made = 0;
    const fixture = create(() => new Promise(resolve => (release = resolve)));
    // Loading once the browser says the chart is on screen
    await drawnState(fixture, 'drawing');
    expect(release).toBeDefined();
    fixture.destroy();
    release!({ init: () => { made++; return {} as ECharts; } });
    await new Promise(resolve => setTimeout(resolve));
    expect(made).toBe(0);
  });

  it('loads nothing when it is destroyed before it comes near the screen or the page is printed', async () => {
    let loads = 0;
    const fixture = create(() => { loads++; return loadCharts(); }, 'below');
    for (let i = 0; i < 3; i++) await new Promise(resolve => requestAnimationFrame(resolve));
    fixture.destroy();
    window.scrollTo(0, document.body.scrollHeight);
    window.dispatchEvent(new Event('beforeprint'));
    for (let i = 0; i < 3; i++) await new Promise(resolve => requestAnimationFrame(resolve));
    expect(loads).toBe(0);
  });

  it('disposes of a drawn chart when it is destroyed', async () => {
    const fixture = create();
    await drawn(fixture);
    const box = (fixture.nativeElement as HTMLElement).querySelector('.chart__box') as HTMLElement;
    fixture.destroy();
    expect(box.querySelector('svg')).toBeNull();
  });
});
