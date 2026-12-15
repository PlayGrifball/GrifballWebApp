import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { feedLine, MatchReplayComponent } from './matchReplay.component';
import { readReplay } from './replayFile';
import { sampleReplayFile } from './replayFile.testing';

const URL = '/api/matches/m-1/replay?v=2026-10-30T23:40:00Z';

describe('MatchReplayComponent', () => {
  let fixture: ComponentFixture<MatchReplayComponent>;
  let component: MatchReplayComponent;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ imports: [MatchReplayComponent], providers: [provideHttpClient(withXhr()), provideHttpClientTesting()] });
    fixture = TestBed.createComponent(MatchReplayComponent);
    component = fixture.componentInstance;
    fixture.componentRef.setInput('matchID', 'm-1');
    fixture.componentRef.setInput('version', '2026-10-30T23:40:00Z');
    fixture.componentRef.setInput('teamNames', ['Red Rampage', 'Blue Bombers']);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  const element = () => fixture.nativeElement as HTMLElement;
  const text = (selector: string) => element().querySelector(selector)?.textContent?.replace(/\s+/g, ' ').trim();
  /** The text of each element matching `selector`, in order. */
  const texts = (selector: string) => [...element().querySelectorAll(selector)].map(e => e.textContent?.replace(/\s+/g, ' ').trim());
  const scoreParts = '.mr-score__name, .mr-score__points, .mr-score__clock';
  const button = (label: string) => [...element().querySelectorAll('button')].find(b => b.textContent?.trim() === label)!;

  /** Answers the replay's request and waits for the page to show it. */
  async function load(file = sampleReplayFile()): Promise<void> {
    fixture.detectChanges();
    http.expectOne(r => decodeURIComponent(r.urlWithParams) === URL).flush(new Blob([JSON.stringify(file)]));
    await new Promise(resolve => setTimeout(resolve));
    await fixture.whenStable();
    fixture.detectChanges();
  }

  /** Moves the slider to `seconds`. */
  async function seek(seconds: number): Promise<void> {
    const slider = element().querySelector<HTMLInputElement>('input.mr-seek')!;
    slider.value = String(seconds);
    slider.dispatchEvent(new Event('input'));
    await fixture.whenStable();
    fixture.detectChanges();
  }

  it('shows a skeleton until the replay is there, then the court at the match\'s start, stopped', async () => {
    fixture.detectChanges();
    expect(element().querySelector('app-skeleton')).not.toBeNull();
    http.expectOne(r => decodeURIComponent(r.urlWithParams) === URL).flush(new Blob([JSON.stringify(sampleReplayFile())]));
    await new Promise(resolve => setTimeout(resolve));
    await fixture.whenStable();
    fixture.detectChanges();

    expect(element().querySelector('app-skeleton')).toBeNull();
    const court = element().querySelector('canvas.mr-court')!;
    expect(court.getAttribute('aria-label')).toBe('The court from above at 0:00: Red Rampage 0, Blue Bombers 0; 2 of 2 players alive.');
    expect(texts(scoreParts)).toEqual(['Red Rampage', '0', 'Blue Bombers', '0', '0:00 / 0:20']);
    expect(button('Play')).toBeDefined();
    expect(component.tick()).toBe(600);
  });

  it('draws the court once the canvas has a size, and again when the moment changes', async () => {
    const drawn = spyOn(CanvasRenderingContext2D.prototype, 'clearRect').and.callThrough();
    document.body.appendChild(element());
    try {
      await load();
      // The canvas is measured a frame after it is on the page
      await new Promise(resolve => setTimeout(resolve, 100));
      await fixture.whenStable();
      const first = drawn.calls.count();
      expect(first).toBeGreaterThan(0);
      const canvas = element().querySelector('canvas')!;
      expect(canvas.width).toBeGreaterThan(0);

      await seek(5);
      expect(drawn.calls.count()).toBeGreaterThan(first);
    } finally {
      element().remove();
    }
  });

  it('says so when the replay cannot be loaded', async () => {
    fixture.detectChanges();
    http.expectOne(r => decodeURIComponent(r.urlWithParams) === URL).flush(new Blob(), { status: 500, statusText: 'Server Error' });
    await new Promise(resolve => setTimeout(resolve));
    await fixture.whenStable();
    fixture.detectChanges();

    expect(text('[role=alert]')).toBe('Could not load the replay right now.');
    expect(element().querySelector('canvas')).toBeNull();
  });

  it('moves through the match with the slider: the clock, the score, who is down and the kill feed follow', async () => {
    await load();

    await seek(12);

    expect(texts(scoreParts)).toEqual(['Red Rampage', '1', 'Blue Bombers', '0', '0:12 / 0:20']);
    expect(element().querySelector('input.mr-seek')!.getAttribute('aria-valuetext')).toBe('0:12 of 0:20');
    expect(texts('.mr-player__name, .mr-player__state')).toEqual(['Ana', 'Bo', 'down']);
    expect(texts('.mr-feed__line > span')).toEqual(['Ana', 'killed', 'Bo', '· Gravity Hammer']);
    expect(element().querySelector('canvas')!.getAttribute('aria-label')).toContain('1 of 2 players alive');
  });

  it('words a death nobody else caused as the player dying, and has a line for no kills', async () => {
    await load();
    expect(text('.mr-feed')).toBe('No kills in the last few seconds.');

    await seek(19);

    expect(texts('.mr-feed__line > span')).toEqual(['Ana', 'died']);
  });

  it('skips ten seconds either way, never past the match\'s ends', async () => {
    await load();

    button('+10 s').click();
    expect(component.seconds()).toBe(10);
    button('+10 s').click();
    button('+10 s').click();
    expect(component.seconds()).toBe(20);
    expect(component.atEnd()).toBeTrue();
    button('−10 s').click();
    button('−10 s').click();
    button('−10 s').click();
    expect(component.seconds()).toBe(0);
    component.seek(Number.NaN);
    expect(component.seconds()).toBe(0);
  });

  it('plays from where it is, at the speed picked, and stops at the end; then plays again from the start', async () => {
    await load();
    await seek(19.9);
    button('4×').click();
    fixture.detectChanges();
    expect(button('4×').getAttribute('aria-pressed')).toBe('true');

    button('Play').click();
    fixture.detectChanges();
    expect(button('Pause')).toBeDefined();
    // A tenth of a match second at four times the speed: a few frames
    await new Promise(resolve => setTimeout(resolve, 250));
    await fixture.whenStable();
    fixture.detectChanges();

    expect(component.atEnd()).toBeTrue();
    expect(component.playing()).toBeFalse();
    button('Play again').click();
    expect(component.tick()).toBe(600);
    expect(component.playing()).toBeTrue();
    button('Play again');
    component.togglePlay();
    expect(component.playing()).toBeFalse();
  });

  it('picks a player from the list, and lets go of them again', async () => {
    await load();
    const bo = [...element().querySelectorAll<HTMLButtonElement>('.mr-player')][1];

    bo.click();
    fixture.detectChanges();
    expect([component.selected(), bo.getAttribute('aria-pressed')]).toEqual([1, 'true']);
    bo.click();
    fixture.detectChanges();
    expect([component.selected(), bo.getAttribute('aria-pressed')]).toEqual([null, 'false']);
  });

  it('turns names and trails off and on', async () => {
    await load();
    const [names, trails] = [...element().querySelectorAll<HTMLInputElement>('.mr-check input')];

    names.click();
    trails.click();
    expect([component.names(), component.trails()]).toEqual([false, false]);
    names.click();
    expect(component.names()).toBeTrue();
  });

  it('calls the teams Team 1 and Team 2 when it is given no names, and does nothing without a replay', () => {
    fixture.componentRef.setInput('teamNames', []);
    fixture.detectChanges();
    expect(component.sides().map(s => s.name)).toEqual(['Team 1', 'Team 2']);
    component.togglePlay();
    component.seek(5);
    expect([component.playing(), component.tick(), component.duration(), component.clock(), component.length(), component.aspect()]).toEqual([false, 0, 0, '0:00', '0:00', 4 / 3]);
    http.expectOne(r => decodeURIComponent(r.urlWithParams) === URL).flush(new Blob(), { status: 404, statusText: 'Not Found' });
  });

  it('reads a kill as a feed line: the killer unless the death was the player\'s own', () => {
    const replay = readReplay(sampleReplayFile());
    expect(feedLine(replay, { tick: 1, victim: 1, killer: 0, weapon: 'Energy Sword' })).toEqual({ tick: 1, killer: replay.players[0], victim: replay.players[1], weapon: 'Energy Sword' });
    expect(feedLine(replay, { tick: 1, victim: 1, killer: 1 }).killer).toBeNull();
    expect(feedLine(replay, { tick: 1, victim: 1, killer: 0, suicide: true }).killer).toBeNull();
    expect(feedLine(replay, { tick: 1, victim: 7 })).toEqual({ tick: 1, killer: null, victim: null, weapon: null });
  });
});
