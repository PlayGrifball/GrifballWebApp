import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatchReplayComponent, seatsMs } from './matchReplay.component';
import { REPLAY_SCENE, ReplayScene } from './replayScene';
import { ownLights } from './gameOwnLight';
import { readReplay } from './replayFile';
import { sampleReplayFile } from './replayFile.testing';
import { feedLine } from './replayEvents';
import { ReplayPlayback } from './replayPlayback';
import { THEATER_STORAGE_KEY } from './replayPreferences';

const URL = '/api/matches/m-1/replay?v=2026-10-30T23:40:00Z';

describe('MatchReplayComponent', () => {
  let fixture: ComponentFixture<MatchReplayComponent>;
  let component: MatchReplayComponent;
  let playback: ReplayPlayback;
  let http: HttpTestingController;

  /** The court each 3D scene was made with. */
  const sceneCourts: unknown[] = [];
  /** The 3D scenes made, each recording what it was asked. */
  let scenes: jasmine.SpyObj<ReplayScene>[];
  /** Tells the newest scene's maker that the browser took its WebGL away. */
  let loseScene: () => void;
  /** Set: the scene cannot be made (no WebGL). */
  let noScene = false;
  /** When set, a scene is made only once this is resolved. */
  let whenMade: Promise<void> | null;
  /** When set, what a scene answers once a Spartan's model is in (or could not be shown); otherwise it is in at once. */
  let whenShown: Promise<boolean> | null;
  /** When set, what a scene answers once a weapon class's clips are in; otherwise they are in at once. */
  let whenClips: Promise<boolean> | null;
  let whenCourt: Promise<boolean> | null;

  beforeEach(() => {
    localStorage.removeItem(THEATER_STORAGE_KEY);
    scenes = [];
    whenMade = null;
    whenShown = null;
    whenClips = null;
    whenCourt = null;
    noScene = false;
    TestBed.configureTestingModule({
      imports: [MatchReplayComponent],
      providers: [
        provideHttpClient(withXhr()),
        provideHttpClientTesting(),
        {
          provide: REPLAY_SCENE,
          useValue: async (_canvas: HTMLCanvasElement, _replay: unknown, court: unknown, _colors: unknown, lost: () => void) => {
            await whenMade;
            if (noScene) throw new Error('no WebGL');
            sceneCourts.push(court);
            const scene = jasmine.createSpyObj<ReplayScene>('ReplayScene', ['show', 'score', 'look', 'flight', 'shot', 'film', 'drawUnseen', 'onDrawn', 'names', 'spartan', 'court', 'plainCourt', 'outlines', 'animations', 'ballModel', 'thruster', 'arms', 'firstPersonAnimations', 'hideMap', 'light', 'handles', 'bend', 'posed', 'unpose', 'dispose']);
            scene.arms.and.resolveTo(true);
            scene.firstPersonAnimations.and.resolveTo(true);
            scene.animations.and.callFake(() => whenClips ?? Promise.resolve(true));
            scene.ballModel.and.resolveTo(true);
            scene.thruster.and.resolveTo(true);
            scene.court.and.callFake(() => whenCourt ?? Promise.resolve(true));
            scene.spartan.and.callFake(() => whenShown ?? Promise.resolve(true));
            scenes.push(scene);
            loseScene = lost;
            return scene;
          },
        },
      ],
    });
    fixture = TestBed.createComponent(MatchReplayComponent);
    component = fixture.componentInstance;
    playback = fixture.debugElement.injector.get(ReplayPlayback);
    fixture.componentRef.setInput('matchID', 'm-1');
    fixture.componentRef.setInput('version', '2026-10-30T23:40:00Z');
    fixture.componentRef.setInput('teamNames', ['Red Rampage', 'Blue Bombers']);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    localStorage.removeItem(THEATER_STORAGE_KEY);
    // The theater asks for the game's clips, which most tests here leave unanswered
    http.match(isClips);
    http.match(isBall);
    http.match(isFirstPersonClips);
    http.verify();
  });

  const isClips = (request: { url: string }) => request.url.startsWith('/api/spartan-animations/');
  const isBall = (request: { url: string }) => request.url === '/api/objects/ball';
  const isFirstPersonClips = (request: { url: string }) => request.url.startsWith('/api/first-person-animations/');
  /** Lets what waits on an answer (a file read, a scene) go on. */
  const settle = () => new Promise(resolve => setTimeout(resolve));
  /** Answers the request for a weapon class's clips: with a file, or (given seconds) "not ready yet, ask again then". */
  const answerClips = async (weapon: string, retryAfter?: number) => {
    const request = http.expectOne(`/api/spartan-animations/${weapon}`);
    if (retryAfter === undefined) request.flush(new Blob([weapon]));
    else request.flush(new Blob(), { status: 503, statusText: 'Service Unavailable', headers: { 'Retry-After': String(retryAfter) } });
    await settle();
  };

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

  it('has its parts take the teams\' colors from the one place that says whose is whose', async () => {
    await load();
    const color = (name: string) => element().style.getPropertyValue(name);
    expect([color('--team-first'), color('--team-second'), color('--team-first-text'), color('--team-second-text')])
      .toEqual(['var(--hud-blue)', 'var(--hud-red)', 'var(--hud-blue-text)', 'var(--hud-red-text)']);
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
    expect(element().querySelector('canvas.mr-court')!.getAttribute('aria-label')).toContain('1 of 2 players alive');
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
    expect(playback.seconds()).toBe(10);
    button('+10 s').click();
    button('+10 s').click();
    expect(playback.seconds()).toBe(20);
    expect(playback.atEnd()).toBeTrue();
    button('−10 s').click();
    button('−10 s').click();
    button('−10 s').click();
    expect(playback.seconds()).toBe(0);
    playback.seek(Number.NaN);
    expect(playback.seconds()).toBe(0);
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

    expect(playback.atEnd()).toBeTrue();
    expect(playback.playing()).toBeFalse();
    button('Play again').click();
    expect(component.tick()).toBe(600);
    expect(playback.playing()).toBeTrue();
    button('Play again');
    playback.togglePlay();
    expect(playback.playing()).toBeFalse();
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
    button('Names').click();
    button('Trails').click();
    fixture.detectChanges();
    expect([component.names(), component.trails()]).toEqual([false, false]);
    expect([button('Names').getAttribute('aria-pressed'), button('Trails').getAttribute('aria-pressed')]).toEqual(['false', 'false']);
    button('Names').click();
    expect(component.names()).toBeTrue();
  });

  it('calls the teams Team 1 and Team 2 when it is given no names, and does nothing without a replay', () => {
    fixture.componentRef.setInput('teamNames', []);
    fixture.detectChanges();
    expect(component.sides().map(s => s.name)).toEqual(['Team 1', 'Team 2']);
    playback.togglePlay();
    playback.seek(5);
    expect([playback.playing(), component.tick(), playback.duration(), component.clock(), component.length(), component.aspect()]).toEqual([false, 0, 0, '0:00', '0:00', 4 / 3]);
    http.expectOne(r => decodeURIComponent(r.urlWithParams) === URL).flush(new Blob(), { status: 404, statusText: 'Not Found' });
  });

  /** Turns to the 3D view and waits for its scene. */
  async function to3d(): Promise<void> {
    button('3D').click();
    await fixture.whenStable();
    fixture.detectChanges();
    await fixture.whenStable();
  }

  it('gives the court\'s own scoreboard the score of the last round\'s start or end, whichever way it is moved', async () => {
    const file = sampleReplayFile();
    await load({ ...file, score: { teams: [[1000, 0, 1], [1100, 0, 2]], rounds: [1160] } });
    await seek(12);
    await to3d();
    const board = () => scenes[0].score.calls.mostRecent().args[0];
    expect(board()).toEqual([2, 0]);

    // Tick 1050, between the round's two scores: the page's score has the first, the board is not redrawn yet
    await seek(7.5);
    expect(component.sides().map(side => side.score)).toEqual([1, 0]);
    expect(board()).toEqual([0, 0]);
    await seek(12);
    expect(board()).toEqual([2, 0]);
  });

  it('turns to a 3D view of the same moment, and back to the flat one, letting go of the scene', async () => {
    await load();
    await seek(12);

    await to3d();

    expect(element().querySelector('canvas.mr-stage')!.getAttribute('aria-label')).toContain('3D view. The court from above at 0:12');
    expect(element().querySelector('canvas.mr-court')).toBeNull();
    expect(scenes).toHaveSize(1);
    // Ana alone is alive at 0:12, and the ball lies where she left it
    const [moments, ball] = scenes[0].show.calls.mostRecent().args;
    expect(moments.map(m => m.player.name)).toEqual(['Ana']);
    expect(ball).toEqual({ x: 100, y: 0, z: null, turn: null });
    expect(scenes[0].look).toHaveBeenCalledWith('orbit', null);
    expect(scenes[0].score.calls.mostRecent().args[0]).toEqual([1, 0]);
    // The flat view's own options are not offered here
    expect(button('Names')).toBeUndefined();

    button('2D').click();
    await fixture.whenStable();
    fixture.detectChanges();
    expect(scenes[0].dispose).toHaveBeenCalledTimes(1);
    expect(element().querySelector('canvas.mr-court')).not.toBeNull();
  });

  it('draws the court\'s own marks in both views when the match\'s details carry its court', async () => {
    const court = { goals: [{ team: 0, x: -140, y: 0, z: 499.8, radius: 5 }], ball: { x: 0, y: 0, z: 499.8 }, spawns: [] };
    fixture.componentRef.setInput('courtMarks', court);
    await load();

    await to3d();

    expect(sceneCourts.at(-1)).toEqual(court);
  });

  it('moves the 3D view with the slider, and holds its camera as asked, on the player picked', async () => {
    await load();
    await to3d();

    await seek(5);
    expect(scenes[0].show.calls.mostRecent().args[0].map(m => m.player.name)).toEqual(['Ana', 'Bo']);

    element().querySelector<HTMLButtonElement>('.mr-player')!.click();
    button('Follow').click();
    await fixture.whenStable();
    fixture.detectChanges();
    expect(scenes[0].look).toHaveBeenCalledWith('follow', 0);
    expect(button('Follow').getAttribute('aria-pressed')).toBe('true');
    button('Top').click();
    await fixture.whenStable();
    expect(scenes[0].look).toHaveBeenCalledWith('top', 0);
    for (const [label, mode] of [['Free', 'free'], ['Third person', 'third'], ['First person', 'first']] as const) {
      button(label).click();
      await fixture.whenStable();
      fixture.detectChanges();
      expect(scenes[0].look).toHaveBeenCalledWith(mode, 0);
      expect(button(label).getAttribute('aria-pressed')).toBe('true');
    }
    button('Court').click();
    await fixture.whenStable();
    expect(scenes[0].look).toHaveBeenCalledWith('orbit', 0);
  });

  it('looks through a player\'s eyes with their own arms, and asks for the first-person clips only then', async () => {
    fixture.componentRef.setInput('users', [{ xuid: '1', userID: 7 }, { xuid: '2', userID: 8 }]);
    await load();
    button('Theater').click();
    fixture.detectChanges();
    await settle();
    fixture.detectChanges();
    http.expectOne('/api/users/7/spartan').flush({ files: ['glb-lite', 'fp-arms'], renderedAt: null });
    // Bo's render was made before the arms were
    http.expectOne('/api/users/8/spartan').flush({ files: ['glb-lite'], renderedAt: null });
    await fixture.whenStable();
    fixture.detectChanges();
    http.expectNone(isFirstPersonClips);

    playback.select(0);
    button('First person').click();
    await fixture.whenStable();
    fixture.detectChanges();
    await settle();

    expect(scenes[0].arms.calls.allArgs()).toEqual([[0, '/api/users/7/spartan/fp-arms']]);
    http.expectOne('/api/first-person-animations/hammer').flush(new Blob(['hammer']));
    await settle();
    http.expectOne('/api/first-person-animations/ball').flush(new Blob(), { status: 503, statusText: 'Service Unavailable', headers: { 'Retry-After': '0' } });
    await settle();
    http.expectOne('/api/first-person-animations/sword').flush(new Blob(), { status: 404, statusText: 'Not Found' });
    await settle();
    await settle();
    // The class not ready is asked for again
    http.expectOne('/api/first-person-animations/ball').flush(new Blob(['ball']));
    await settle();
    expect(scenes[0].firstPersonAnimations.calls.allArgs().map(([weapon, url]) => [weapon, url.split(':')[0]])).toEqual([['hammer', 'blob'], ['ball', 'blob']]);

    // Through Bo's eyes: no arms to take (he is seen through as before), and the clips are not asked for again
    playback.select(1);
    fixture.detectChanges();
    await fixture.whenStable();
    await settle();
    expect(scenes[0].arms).toHaveBeenCalledTimes(1);
    http.expectNone(isFirstPersonClips);
  });

  it('asks for no more first-person clips for a theater turned from', async () => {
    await load();
    button('Theater').click();
    fixture.detectChanges();
    await settle();
    playback.select(0);
    button('First person').click();
    await fixture.whenStable();
    fixture.detectChanges();
    await settle();
    const hammer = http.expectOne('/api/first-person-animations/hammer');

    button('2D').click();
    fixture.detectChanges();
    await fixture.whenStable();
    hammer.flush(new Blob(['hammer']));
    await settle();
    await settle();

    expect(scenes[0].firstPersonAnimations).not.toHaveBeenCalled();
    http.expectNone(isFirstPersonClips);
  });

  it('gives the theater a canvas of its own, not the one the 3D view let go of', async () => {
    await load();
    await to3d();
    const first = element().querySelector('canvas.mr-stage');

    button('Theater').click();
    fixture.detectChanges();
    await new Promise(resolve => setTimeout(resolve));
    fixture.detectChanges();

    const second = element().querySelector('canvas.mr-stage');
    expect(second).not.toBeNull();
    expect(second).not.toBe(first);
    expect(scenes).toHaveSize(2);
  });

  it('says so when the 3D view cannot be made at all', async () => {
    noScene = true;
    await load();
    button('3D').click();
    fixture.detectChanges();
    await new Promise(resolve => setTimeout(resolve));
    fixture.detectChanges();

    expect(text('[role=alert]')).toContain('The 2D view still works');
    expect(scenes).toHaveSize(0);
  });

  it('gives the theater the game\'s own clips, the hammer\'s first: the 3D view\'s figures need none', async () => {
    const made = spyOn(globalThis.URL, 'createObjectURL').and.callThrough();
    const freed = spyOn(globalThis.URL, 'revokeObjectURL').and.callThrough();
    await load();
    await to3d();
    http.expectNone(isClips);

    button('Theater').click();
    fixture.detectChanges();
    await settle();
    await fixture.whenStable();
    // One at a time, each handed to the scene as a file of its own
    for (const weapon of ['hammer', 'ball', 'sword', 'shared']) {
      await answerClips(weapon);
      await settle();
    }

    expect(scenes[1].animations.calls.allArgs().map(([weapon, url]) => [weapon, url.split(':')[0]])).toEqual([['hammer', 'blob'], ['ball', 'blob'], ['sword', 'blob'], ['shared', 'blob']]);
    // Each file's address is let go of once the scene has read it
    expect(freed.calls.allArgs().flat()).toEqual(made.calls.all().map(call => call.returnValue));
    http.expectNone(isClips);
  });

  it('asks again for clips the server does not have yet, after the wait it names, and gives up on those it never will', async () => {
    await load();
    button('Theater').click();
    fixture.detectChanges();
    await settle();
    await fixture.whenStable();

    // The hammer's are being made, the ball's are there, the sword's cannot be had
    await answerClips('hammer', 0);
    await answerClips('ball');
    http.expectOne('/api/spartan-animations/sword').flush(new Blob(), { status: 404, statusText: 'Not Found' });
    await settle();
    // An older render service has none for all of them together
    http.expectOne('/api/spartan-animations/shared').flush(new Blob(), { status: 404, statusText: 'Not Found' });
    await settle();
    expect(scenes[0].animations.calls.allArgs().map(([weapon]) => weapon)).toEqual(['ball']);

    // Asked again: only the hammer's, and then they are there
    await settle();
    await answerClips('hammer', 0);
    await settle();
    await answerClips('hammer');
    await settle();
    expect(scenes[0].animations.calls.allArgs().map(([weapon]) => weapon)).toEqual(['ball', 'hammer']);
    http.expectNone(isClips);
  });

  it('gives up quietly on clips still not ready after the tenth try, the theater keeping its fallback pose', async () => {
    await load();
    button('Theater').click();
    fixture.detectChanges();
    await settle();
    await fixture.whenStable();

    // The ball's and sword's cannot be had; the hammer's are never ready
    http.expectOne('/api/spartan-animations/hammer').flush(new Blob(), { status: 503, statusText: 'Service Unavailable', headers: { 'Retry-After': '0' } });
    await settle();
    http.expectOne('/api/spartan-animations/ball').flush(new Blob(), { status: 404, statusText: 'Not Found' });
    await settle();
    http.expectOne('/api/spartan-animations/sword').flush(new Blob(), { status: 404, statusText: 'Not Found' });
    await settle();
    http.expectOne('/api/spartan-animations/shared').flush(new Blob(), { status: 404, statusText: 'Not Found' });
    await settle();
    // Nine tries more, each waiting its turn
    for (let tries = 2; tries <= 10; tries++) {
      await settle();
      await answerClips('hammer', 0);
    }
    await settle();
    await settle();

    http.expectNone(isClips);
    expect(scenes[0].animations).not.toHaveBeenCalled();
  });

  it('asks for no more clips once the theater is turned from', async () => {
    let hammerIn!: (read: boolean) => void;
    whenClips = new Promise<boolean>(resolve => { hammerIn = resolve; });
    await load();
    button('Theater').click();
    fixture.detectChanges();
    await settle();
    await fixture.whenStable();
    await answerClips('hammer');
    expect(scenes[0].animations).toHaveBeenCalledTimes(1);

    button('2D').click();
    fixture.detectChanges();
    await fixture.whenStable();
    hammerIn(true);
    await settle();

    // The ball's and the sword's are not asked for a scene that has gone
    http.expectNone(isClips);
  });

  it('gives a scene that has gone no clips that were on their way, and does not ask again for those not ready', async () => {
    await load();
    button('Theater').click();
    fixture.detectChanges();
    await settle();
    await fixture.whenStable();
    await answerClips('hammer', 0);
    const ball = http.expectOne('/api/spartan-animations/ball');

    button('2D').click();
    fixture.detectChanges();
    await fixture.whenStable();
    ball.flush(new Blob(['ball']));
    await settle();
    await settle();

    expect(scenes[0].animations).not.toHaveBeenCalled();
    http.expectNone(isClips);
  });

  it('gives the theater the stored ball model as a file of its own address, let go of once the scene has read it', async () => {
    const made = spyOn(globalThis.URL, 'createObjectURL').and.callThrough();
    const freed = spyOn(globalThis.URL, 'revokeObjectURL').and.callThrough();
    await load();
    button('Theater').click();
    fixture.detectChanges();
    await settle();
    await fixture.whenStable();

    http.expectOne(isBall).flush(new Blob(['glTF']));
    await settle();

    expect(scenes[0].ballModel.calls.allArgs().map(([url]) => url.split(':')[0])).toEqual(['blob']);
    expect(freed.calls.allArgs().flat()).toContain(made.calls.mostRecent().returnValue);
    http.expectNone(isBall);
  });

  it('asks again for the ball model after the wait the server names, and keeps the sphere when there is none', async () => {
    await load();
    button('Theater').click();
    fixture.detectChanges();
    await settle();
    await fixture.whenStable();

    http.expectOne(isBall).flush(new Blob(), { status: 503, statusText: 'Service Unavailable', headers: { 'Retry-After': '0' } });
    await settle();
    await settle();
    http.expectOne(isBall).flush(new Blob(), { status: 404, statusText: 'Not Found' });
    await settle();

    expect(scenes[0].ballModel).not.toHaveBeenCalled();
    http.expectNone(isBall);
  });

  it('gives a scene that has gone no ball model', async () => {
    await load();
    button('Theater').click();
    fixture.detectChanges();
    await settle();
    await fixture.whenStable();
    const first = http.expectOne(isBall);

    button('2D').click();
    fixture.detectChanges();
    await fixture.whenStable();
    first.flush(new Blob(['glTF']));
    await settle();
    await settle();

    expect(scenes[0].ballModel).not.toHaveBeenCalled();
  });

  it('gives up on a ball model that is never ready after the tenth ask', async () => {
    await load();
    button('Theater').click();
    fixture.detectChanges();
    await settle();
    await fixture.whenStable();
    for (let tries = 1; tries <= 10; tries++) {
      http.expectOne(isBall).flush(new Blob(), { status: 503, statusText: 'Service Unavailable', headers: { 'Retry-After': '0' } });
      await settle();
      await settle();
    }
    expect(scenes[0].ballModel).not.toHaveBeenCalled();
    http.expectNone(isBall);
  });

  it('stands the players in the map\'s real court in the theater, when it has a model', async () => {
    fixture.componentRef.setInput('courtModel', '/api/maps/a/b/court-model');
    await load();
    await to3d();
    expect(scenes[0].court).not.toHaveBeenCalled();

    button('Theater').click();
    fixture.detectChanges();
    await new Promise(resolve => setTimeout(resolve));
    fixture.detectChanges();

    expect(scenes[1].court.calls.allArgs()).toEqual([['/api/maps/a/b/court-model', jasmine.any(Function)]]);
  });

  it('asks a phone for the court\'s phone copy: its pictures already as small as a phone keeps them', async () => {
    spyOnProperty(window, 'innerWidth').and.returnValue(390);
    fixture.componentRef.setInput('courtModel', '/api/maps/a/b/court-model');
    await load();
    await to3d();

    button('Theater').click();
    fixture.detectChanges();
    await new Promise(resolve => setTimeout(resolve));
    fixture.detectChanges();

    expect(scenes[1].court.calls.allArgs()).toEqual([['/api/maps/a/b/court-model?phone=true', jasmine.any(Function)]]);
  });

  /** Turns to the theater and lets its scene be made. */
  const toTheater = async () => {
    button('Theater').click();
    fixture.detectChanges();
    await new Promise(resolve => setTimeout(resolve));
    fixture.detectChanges();
  };
  const pressed = (label: string) => button(label).getAttribute('aria-pressed');

  it('offers the real map and the plain court next to the camera, the real map chosen, and the outlines on', async () => {
    fixture.componentRef.setInput('courtModel', '/api/maps/a/b/court-model');
    await load();
    await toTheater();

    expect(element().querySelector('[role=group][aria-label=Court]')).not.toBeNull();
    expect(element().querySelector('[role=group][aria-label=Outlines]')).not.toBeNull();
    expect([pressed('Real map'), pressed('Plain court'), pressed('Outlines on'), pressed('Outlines off')]).toEqual(['true', 'false', 'true', 'false']);
    expect(scenes[0].outlines).toHaveBeenCalledWith(true);
    expect(scenes[0].court).toHaveBeenCalledTimes(1);
  });

  it('does not load the court at all on the plain court, and loads it when the real map is chosen again', async () => {
    fixture.componentRef.setInput('courtModel', '/api/maps/a/b/court-model');
    await load();
    await toTheater();
    expect(scenes[0].court).toHaveBeenCalledTimes(1);

    button('Plain court').click();
    fixture.detectChanges();
    expect(scenes[0].plainCourt).toHaveBeenCalled();
    expect([pressed('Real map'), pressed('Plain court')]).toEqual(['false', 'true']);
    expect(JSON.parse(localStorage.getItem(THEATER_STORAGE_KEY)!)).toEqual({ map: 'plain', outlines: true, events: 'goals', sound: false });

    button('Real map').click();
    fixture.detectChanges();
    expect(scenes[0].court).toHaveBeenCalledTimes(2);
    expect(JSON.parse(localStorage.getItem(THEATER_STORAGE_KEY)!)).toEqual({ map: 'real', outlines: true, events: 'goals', sound: false });
  });

  it('leaves the map out of the picture without letting go of it, and lights it as asked', async () => {
    fixture.componentRef.setInput('courtModel', '/api/maps/a/b/court-model');
    await load();
    await toTheater();
    expect(scenes[0].hideMap.calls.mostRecent().args).toEqual([false]);
    expect(scenes[0].light.calls.mostRecent().args).toEqual([null]);

    button('No map').click();
    button('Night').click();
    fixture.detectChanges();
    expect(scenes[0].hideMap.calls.mostRecent().args).toEqual([true]);
    expect(scenes[0].light.calls.mostRecent().args).toEqual([ownLights.night]);
    expect(scenes[0].court).toHaveBeenCalledTimes(1);
    expect(element().querySelector('app-replay-light input')).not.toBeNull();

    button('Plain court').click();
    fixture.detectChanges();
    expect(scenes[0].light.calls.mostRecent().args).toEqual([null]);
    expect(element().querySelector('app-replay-light')).toBeNull();
  });

  it('has the dots to pose a Spartan while the film stands', async () => {
    await load();
    await toTheater();
    scenes[0].handles.and.returnValue([]);
    button('Pose a Spartan').click();
    fixture.detectChanges();
    expect(element().querySelector('app-replay-posing')).not.toBeNull();
    expect(pressed('Follow')).toBe('true');
    playback.togglePlay();
    fixture.detectChanges();
    expect(element().querySelector('app-replay-posing')).toBeNull();
    playback.togglePlay();
  });

  it('starts on the plain court, never asking for the real one, when the visitor chose it last time', async () => {
    localStorage.setItem(THEATER_STORAGE_KEY, JSON.stringify({ map: 'plain', outlines: false, events: 'goals' }));
    // The one made before the choice was kept would ask for the replay too
    fixture.destroy();
    fixture = TestBed.createComponent(MatchReplayComponent);
    component = fixture.componentInstance;
    playback = fixture.debugElement.injector.get(ReplayPlayback);
    fixture.componentRef.setInput('matchID', 'm-1');
    fixture.componentRef.setInput('version', '2026-10-30T23:40:00Z');
    fixture.componentRef.setInput('courtModel', '/api/maps/a/b/court-model');
    await load();
    await toTheater();

    expect(scenes[0].court).not.toHaveBeenCalled();
    expect(scenes[0].outlines).toHaveBeenCalledWith(false);
    expect([pressed('Plain court'), pressed('Outlines off')]).toEqual(['true', 'true']);
    // Lost on the plain court: there is no court to drop, so it only says so
    loseScene();
    fixture.detectChanges();
    expect(text('[role=alert]')).toContain('no graphics memory');
    expect(component.courtDropped()).toBeFalse();
  });

  it('asks for the sounds once the sound is turned on in a 3D view, and keeps the choice', async () => {
    await load();
    expect(button('Sound on')).toBeUndefined();
    button('3D').click();
    fixture.detectChanges();
    await settle();
    fixture.detectChanges();
    expect(button('Sound off').getAttribute('aria-pressed')).toBe('true');
    http.expectNone('/api/objects/sounds');
    button('Sound on').click();
    fixture.detectChanges();
    http.expectOne('/api/objects/sounds').flush(new Blob(), { status: 503, statusText: 'Service Unavailable' });
    await settle();
    expect(playback.says()).toBe('The sounds are not here yet');
    expect(JSON.parse(localStorage.getItem(THEATER_STORAGE_KEY)!).sound).toBeTrue();
  });

  it('turns the outlines off and on, and keeps the choice', async () => {
    await load();
    await toTheater();

    button('Outlines off').click();
    fixture.detectChanges();
    expect(scenes[0].outlines).toHaveBeenCalledWith(false);
    expect(JSON.parse(localStorage.getItem(THEATER_STORAGE_KEY)!)).toEqual({ map: 'real', outlines: false, events: 'goals', sound: false });
    button('Outlines on').click();
    fixture.detectChanges();
    expect(scenes[0].outlines.calls.mostRecent().args).toEqual([true]);
  });

  it('uses the defaults when what is kept is not a choice, or storage is blocked', async () => {
    localStorage.setItem(THEATER_STORAGE_KEY, '{"map":"moon","outlines":"yes"}');
    const fresh = () => {
      fixture = TestBed.createComponent(MatchReplayComponent);
      return fixture.componentInstance;
    };
    expect([fresh().map(), fresh().outlines()]).toEqual(['real', true]);
    localStorage.setItem(THEATER_STORAGE_KEY, 'not json');
    expect([fresh().map(), fresh().outlines()]).toEqual(['real', true]);
    localStorage.setItem(THEATER_STORAGE_KEY, 'null');
    expect([fresh().map(), fresh().outlines()]).toEqual(['real', true]);
    spyOn(Storage.prototype, 'setItem').and.throwError('blocked');
    const blocked = fresh();
    fixture.debugElement.injector.get(ReplayPlayback).chooseMap('plain');
    expect(blocked.map()).toBe('plain');
  });

  describe('the Thruster', () => {
    /** The theater of a match where Ana and Bo use theirs in every life, or in none, with Ana's Spartan. */
    const theater = async (used: boolean) => {
      fixture.componentRef.setInput('users', [{ xuid: '1', userID: 7 }]);
      const file = sampleReplayFile();
      await load(sampleReplayFile({ weapons: [[600, 0, 'Gravity Hammer']] as unknown as ReturnType<typeof sampleReplayFile>['weapons'], actions: { ...file.actions, thrust: used ? [[700, 0], [700, 1]] : [] } }));
      button('Theater').click();
      fixture.detectChanges();
      await settle();
      fixture.detectChanges();
      http.expectOne('/api/users/7/spartan').flush({ files: ['glb'], renderedAt: null });
      for (let i = 0; i < 4; i++) {
        await settle();
        fixture.detectChanges();
      }
    };
    const address = '/api/objects/thruster';

    it('is given to the scene before the Spartans, where everybody has one', async () => {
      await theater(true);
      expect(scenes[0].spartan).not.toHaveBeenCalled();
      http.expectOne(address).flush(new Blob(['glTF']));
      await settle();
      await settle();
      expect(scenes[0].thruster).toHaveBeenCalledOnceWith(jasmine.stringMatching(/^blob:/));
      expect(scenes[0].thruster).toHaveBeenCalledBefore(scenes[0].spartan);
    });

    it('is not waited for when the server has none to give', async () => {
      await theater(true);
      http.expectOne(address).flush(new Blob(), { status: 503, statusText: 'Service Unavailable', headers: { 'Retry-After': '30' } });
      await settle();
      await settle();
      expect(scenes[0].thruster).not.toHaveBeenCalled();
      expect(scenes[0].spartan).toHaveBeenCalledTimes(1);
      http.expectNone(address);
    });

    it('is not asked for where nobody uses one', async () => {
      await theater(false);
      http.expectNone(address);
      expect(scenes[0].spartan).toHaveBeenCalledTimes(1);
    });
  });

  it('shows the players\' own Spartans in the theater: only there are they looked for', async () => {
    fixture.componentRef.setInput('users', [{ xuid: '1', userID: 7 }, { xuid: '2', userID: 8 }, { xuid: '9', userID: 9 }]);
    await load();
    await to3d();
    http.expectNone(r => r.url.includes('/spartan'));
    expect(element().querySelector('.mr-spartans')).toBeNull();

    button('Theater').click();
    fixture.detectChanges();
    // The Spartans are being looked for, so the page is not at rest yet: only the scene's making is waited for
    await new Promise(resolve => setTimeout(resolve));
    fixture.detectChanges();
    // Another view, another scene: the 3D one is let go of
    expect(scenes[0].dispose).toHaveBeenCalledTimes(1);
    expect(element().querySelector('canvas.mr-stage')!.getAttribute('aria-label')).toContain('Theater view.');
    expect(text('.mr-spartans')).toBe('Loading the players\' Spartans…');
    http.expectOne('/api/users/7/spartan').flush({ files: ['glb'], renderedAt: '2026-11-30T10:00:00Z' });
    // Bo has no model; the third account is nobody in this replay
    http.expectOne('/api/users/8/spartan').flush({ files: [], renderedAt: null });
    http.expectOne('/api/users/9/spartan').flush({ files: ['glb'], renderedAt: null });
    await fixture.whenStable();
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();

    expect(scenes[0].spartan).not.toHaveBeenCalled();
    expect(scenes[1].spartan.calls.allArgs()).toEqual([[0, '/api/users/7/spartan/glb?v=2026-11-30T10%3A00%3A00Z']]);
    expect(text('.mr-spartans')).toBe('1 of 2 players shown as their Spartan');

    // Back in the 3D view everyone is a figure again: a new scene, given no Spartans
    await to3d();
    expect(scenes[2].spartan).not.toHaveBeenCalled();
  });

  it('says the Spartans are loading until their models are in, and forgets one whose view was turned from', async () => {
    /** Turns to the theater and waits for its scene. */
    const toTheater = async () => {
      button('Theater').click();
      fixture.detectChanges();
      await new Promise(resolve => setTimeout(resolve));
      fixture.detectChanges();
      await fixture.whenStable();
      fixture.detectChanges();
    };
    /** Lets what is already on its way arrive, and the page show it. */
    const settle = async () => {
      await new Promise(resolve => setTimeout(resolve));
      fixture.detectChanges();
      await fixture.whenStable();
      fixture.detectChanges();
    };
    let arrive!: (shown: boolean) => void;
    whenShown = new Promise<boolean>(resolve => { arrive = resolve; });
    fixture.componentRef.setInput('users', [{ xuid: '1', userID: 7 }]);
    await load();
    button('Theater').click();
    fixture.detectChanges();
    await new Promise(resolve => setTimeout(resolve));
    fixture.detectChanges();
    http.expectOne('/api/users/7/spartan').flush({ files: ['glb'], renderedAt: null });
    await fixture.whenStable();
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();

    // Found, but its model (a large file) is still on its way
    expect(scenes[0].spartan).toHaveBeenCalledTimes(1);
    expect(text('.mr-spartans')).toBe('Loading the players\' Spartans…');
    arrive(true);
    await settle();
    expect(text('.mr-spartans')).toBe('1 of 2 players shown as their Spartan');

    // Turned from while a model is on its way: it arrives for a scene that is gone, and is not counted in the next
    await to3d();
    whenShown = new Promise<boolean>(resolve => { arrive = resolve; });
    await toTheater();
    await settle();
    expect(text('.mr-spartans')).toBe('Loading the players\' Spartans…');
    await to3d();
    whenShown = Promise.resolve(false);
    arrive(true);
    await toTheater();
    await settle();
    // This scene's own could not be shown
    expect(text('.mr-spartans')).toBe('0 of 2 players shown as their Spartan');
  });

  describe('with everyone\'s Spartan and the map\'s court', () => {
    /** What the scene was asked to load, in order, each with what ends it. */
    let asked: { url: string, shown: (shown: boolean) => void }[];
    const urls = () => asked.map(({ url }) => url.replace('/api/users/', ''));
    const go = async () => {
      for (let turns = 0; turns < 3; turns++) {
        await new Promise(resolve => setTimeout(resolve));
        fixture.detectChanges();
      }
    };
    /** Turns to the theater with two players' Spartans found and the court asked for, its file still to come. */
    const theater = async (files: string[][], court = new Promise<boolean>(() => undefined), file = sampleReplayFile()) => {
      asked = [];
      whenCourt = court;
      fixture.componentRef.setInput('users', files.map((_, i) => ({ xuid: `${i + 1}`, userID: 7 + i })));
      fixture.componentRef.setInput('courtModel', '/api/maps/a/b/court-model');
      await load(file);
      button('Theater').click();
      await go();
      scenes[0].spartan.and.callFake((_player, url) => new Promise(shown => asked.push({ url, shown })));
      files.forEach((some, i) => http.expectOne(`/api/users/${7 + i}/spartan`).flush({ files: some, renderedAt: null }));
      await go();
    };

    it('asks for no Spartan before the court\'s file is here: together they would all be there last', async () => {
      await theater([['glb-lite'], ['glb-lite']]);
      expect(asked).toEqual([]);
      expect(text('.mr-spartans')).toBe('Loading the players\' Spartans…');

      // Its file is here, the court itself not shown yet
      scenes[0].court.calls.mostRecent().args[1]!();
      await go();

      expect(urls()).toEqual(['7/spartan/glb-lite', '8/spartan/glb-lite']);
    });

    it('goes on to them when the court cannot be loaded', async () => {
      await theater([['glb-lite'], []], Promise.resolve(false));
      expect(scenes[0].court.calls.mostRecent().args[1]).toBeDefined();
      expect(urls()).toEqual(['7/spartan/glb-lite']);
    });

    it('waits for nothing once the plain court is chosen', async () => {
      await theater([['glb-lite'], []]);
      expect(asked).toEqual([]);
      playback.chooseMap('plain');
      await go();
      expect(urls()).toEqual(['7/spartan/glb-lite']);
    });

    it('shows everyone\'s small copy first, on the plain court, then asks for the court, then for the models, two at a time and the picked player\'s before the others\'', async () => {
      await theater([['glb-lite', 'glb-phone'], ['glb-lite', 'glb-phone']]);
      expect(urls()).toEqual(['7/spartan/glb-phone', '8/spartan/glb-phone']);
      expect(scenes[0].court).not.toHaveBeenCalled();

      // Bo is picked; his model waits for his small copy, which would take its place
      playback.select(1);
      asked[0].shown(true);
      await go();
      expect(urls()).toHaveSize(2);
      expect(text('.mr-spartans')).withContext('the models are still to come').toBe('Loading the players\' Spartans…');
      expect(component.spartansShown()).toBe(1);
      asked[1].shown(true);
      await go();
      expect(urls()).toHaveSize(2);
      expect(scenes[0].court).toHaveBeenCalledTimes(1);
      scenes[0].court.calls.mostRecent().args[1]!();
      await go();
      expect(urls().slice(2)).toEqual(['8/spartan/glb-lite', '7/spartan/glb-lite']);
      expect(component.spartansShown()).toBe(2);

      asked[2].shown(true);
      asked[3].shown(false);
      await go();
      // Each counted once; the one whose model did not come keeps the small copy
      expect(text('.mr-spartans')).toBe('2 of 2 players shown as their Spartan');
    });

    it('asks for the court after some seconds whoever is still to come: a small copy not begun by then comes after the court\'s file', async () => {
      const file = sampleReplayFile(), later = window.setTimeout.bind(window), waits: (() => void)[] = [];
      spyOn(window, 'setTimeout').and.callFake(((todo: () => void, ms?: number) => (ms === seatsMs ? waits.push(todo) : later(todo, ms))) as never);
      await theater([['glb-lite', 'glb-phone'], ['glb-lite', 'glb-phone'], ['glb-lite', 'glb-phone']], undefined, { ...file, players: file.players.map(player => ({ team: 1, ...player })) });
      expect(scenes[0].court).not.toHaveBeenCalled();

      waits.at(-1)!();
      await go();
      expect(scenes[0].court).toHaveBeenCalledTimes(1);
      expect(urls()).toEqual(['7/spartan/glb-phone', '8/spartan/glb-phone']);
      // A model still waits for its player's small copy
      scenes[0].court.calls.mostRecent().args[1]!();
      await go();
      expect(urls().slice(2)).toEqual(['9/spartan/glb-phone']);
      asked[0].shown(true);
      asked[1].shown(true);
      await go();
      expect(urls().slice(3)).toEqual([jasmine.stringMatching(/^[78]\/spartan\/glb-lite$/)]);
    });

    it('asks for no more of them for a theater turned from', async () => {
      await theater([['glb-lite', 'glb-phone'], ['glb-lite', 'glb-phone']]);
      button('2D').click();
      await go();
      asked[0].shown(true);
      asked[1].shown(true);
      await go();

      expect(urls()).toEqual(['7/spartan/glb-phone', '8/spartan/glb-phone']);
      expect(component.spartansShown()).toBe(0);
    });
  });

  it('shows figures in the theater when no player has an account', async () => {
    await load();

    button('Theater').click();
    await fixture.whenStable();
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();

    http.expectNone(r => r.url.endsWith('/spartan'));
    expect(text('.mr-spartans')).toBe('0 of 2 players shown as their Spartan');
  });

  it('makes the theater again on the plain court when the map\'s real court costs it its graphics, and only once', async () => {
    fixture.componentRef.setInput('courtModel', '/api/maps/a/b/court-model');
    await load();
    button('Theater').click();
    fixture.detectChanges();
    await new Promise(resolve => setTimeout(resolve));
    fixture.detectChanges();
    expect(scenes[0].court).toHaveBeenCalledTimes(1);

    loseScene();
    fixture.detectChanges();
    await new Promise(resolve => setTimeout(resolve));
    fixture.detectChanges();
    await new Promise(resolve => setTimeout(resolve));
    fixture.detectChanges();

    // A new canvas, a new scene, and no court asked of it
    expect(element().querySelector('[role=alert]')).toBeNull();
    expect(scenes).toHaveSize(2);
    expect(scenes[1].court).not.toHaveBeenCalled();
    expect(text('.mr-court-dropped')).toContain('shown on the plain court');
    // Lost again, there is nothing lighter to fall back to
    loseScene();
    fixture.detectChanges();
    expect(text('[role=alert]')).toContain('no graphics memory');
  });

  it('says so when the 3D view runs out of graphics memory, and turns back to the flat view', async () => {
    await load();
    await to3d();

    loseScene();
    fixture.detectChanges();
    expect(text('[role=alert]')).toContain('no graphics memory');
    expect(element().querySelector('canvas.mr-stage')).toBeNull();

    button('2D').click();
    fixture.detectChanges();
    expect(element().querySelector('[role=alert]')).toBeNull();
    expect(component.sceneLost()).toBeFalse();
  });

  it('lets go of a scene that is ready only after the view was turned from', async () => {
    await load();
    let made!: () => void;
    whenMade = new Promise<void>(resolve => { made = resolve; });

    button('3D').click();
    await fixture.whenStable();
    fixture.detectChanges();
    button('2D').click();
    await fixture.whenStable();
    fixture.detectChanges();
    made();
    await new Promise(resolve => setTimeout(resolve));

    expect(scenes).toHaveSize(1);
    expect(scenes[0].dispose).toHaveBeenCalledTimes(1);
    expect(scenes[0].show).not.toHaveBeenCalled();
  });

  it('reads a kill as a feed line: the killer unless the death was the player\'s own', () => {
    const replay = readReplay(sampleReplayFile());
    expect(feedLine(replay, { tick: 1, victim: 1, killer: 0, weapon: 'Energy Sword' })).toEqual({ tick: 1, killer: replay.players[0], victim: replay.players[1], weapon: 'Energy Sword' });
    expect(feedLine(replay, { tick: 1, victim: 1, killer: 1 }).killer).toBeNull();
    expect(feedLine(replay, { tick: 1, victim: 1, killer: 0, suicide: true }).killer).toBeNull();
    expect(feedLine(replay, { tick: 1, victim: 7 })).toEqual({ tick: 1, killer: null, victim: null, weapon: null });
  });
});
