import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import type { SpartanProfileDto } from '@api/models';
import { LINEUP_SCENE, LineupScene, LineupSceneFactory } from './lineupScene';
import { dealMoves, LINEUP_MOVES, TeamSpartansComponent } from './teamSpartans.component';
import { LineupPlayer, lineupOrder } from './teamSpartans.store';

function profile(changes: Partial<SpartanProfileDto> = {}): SpartanProfileDto {
  return { choice: null, files: [], hasEquippedSet: true, progress: null, queuePosition: null, retryAt: null, renderError: null, renderState: null, renderedAt: null, weapon: null, ...changes };
}

describe('lineupOrder', () => {
  const player = (name: string, isCaptain = false) => ({ name, isCaptain });

  it('puts the captain in the middle and the others either side of them, outwards in roster order', () => {
    const order = lineupOrder([player('a'), player('b'), player('Cap', true), player('c'), player('d')]);
    expect(order.map(p => p.name)).toEqual(['c', 'a', 'Cap', 'b', 'd']);
  });

  it('keeps a team without a captain in roster order from the middle out', () => {
    expect(lineupOrder([player('a'), player('b'), player('c')]).map(p => p.name)).toEqual(['c', 'a', 'b']);
  });
});

describe('dealMoves', () => {
  it('gives each place its own move while there are enough, then deals them again', () => {
    const moves = dealMoves(LINEUP_MOVES.length + 2, () => 0.5);
    expect(new Set(moves.slice(0, LINEUP_MOVES.length)).size).toBe(LINEUP_MOVES.length);
    expect(moves.slice(LINEUP_MOVES.length)).toEqual(moves.slice(0, 2));
  });

  it('shuffles the moves: a different draw, a different row', () => {
    expect(dealMoves(4, () => 0)).not.toEqual(dealMoves(4, () => 0.99));
  });
});

describe('TeamSpartansComponent', () => {
  let fixture: ComponentFixture<TeamSpartansComponent>;
  let http: HttpTestingController;
  let placed: { index: number; url: string; clips: readonly string[] }[];
  let made: { places: number; canvas: HTMLCanvasElement }[];
  let disposed: number;
  let fail: Set<string>;
  let factory: LineupSceneFactory;
  let lose: () => void;

  const grif: LineupPlayer = { userID: 1, gamertag: 'Grif', isCaptain: false };
  const sarge: LineupPlayer = { userID: 2, gamertag: 'Sarge', isCaptain: true };
  const simmons: LineupPlayer = { userID: 3, gamertag: 'Simmons', isCaptain: false };

  beforeEach(() => {
    placed = [];
    made = [];
    disposed = 0;
    fail = new Set();
    const scene: LineupScene = {
      place: async (index, url, clips) => {
        if (fail.has(url)) throw new Error('not a model');
        placed.push({ index, url, clips });
        return clips[0];
      },
      dispose: () => { disposed++; },
    };
    factory = async (canvas, places, lost) => { made.push({ canvas, places }); lose = lost; return scene; };
    TestBed.configureTestingModule({
      providers: [provideHttpClient(withXhr()), provideHttpClientTesting(), provideRouter([]), { provide: LINEUP_SCENE, useFactory: () => factory }],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  function create(players: readonly LineupPlayer[]): void {
    fixture = TestBed.createComponent(TeamSpartansComponent);
    fixture.componentRef.setInput('players', players);
    fixture.componentRef.setInput('teamName', 'Red Team');
    fixture.detectChanges();
  }
  async function settle(): Promise<void> {
    for (let i = 0; i < 4; i++) {
      await fixture.whenStable();
      fixture.detectChanges();
      await new Promise<void>(resolve => setTimeout(resolve));
    }
  }
  async function answer(answers: Record<number, SpartanProfileDto | 'missing'>): Promise<void> {
    for (const [id, body] of Object.entries(answers)) {
      const request = http.expectOne({ method: 'GET', url: `/api/users/${id}/spartan` });
      if (body === 'missing') request.flush(null, { status: 404, statusText: 'Not Found' });
      else request.flush(body);
    }
    await settle();
  }
  const el = () => fixture.nativeElement as HTMLElement;
  const names = () => Array.from(el().querySelectorAll('.team-spartans__names a')).map(a => a.textContent!.trim());
  const glb = (renderedAt: string | null = null) => profile({ files: ['neutral-body', 'glb'], renderedAt });

  it('stands every player with a 3D Spartan in a row, captain in the middle, each doing a move of their own', async () => {
    create([grif, sarge, simmons]);
    await answer({ 1: glb('2026-12-04T21:34:08Z'), 2: glb(), 3: glb() });

    expect(names()).toEqual(['Grif', 'Sarge', 'Simmons']);
    expect(made.map(m => m.places)).toEqual([3]);
    expect(made[0].canvas).toBe(el().querySelector('canvas')!);
    expect(placed.map(p => [p.index, p.url])).toEqual([
      [0, `/api/users/1/spartan/glb?v=${encodeURIComponent('2026-12-04T21:34:08Z')}`],
      [1, '/api/users/2/spartan/glb'],
      [2, '/api/users/3/spartan/glb'],
    ]);
    // A move each, none the same, then the stance or neutral pose for a model without it
    const moves = placed.map(p => p.clips[0]);
    expect(new Set(moves).size).toBe(3);
    for (const p of placed) expect(p.clips.slice(1)).toEqual(['stance', 'neutral']);
    expect(Array.from(el().querySelectorAll('.team-spartans__move')).map(m => m.textContent!.trim())).toEqual(moves);
    expect(el().textContent).not.toContain('Loading the Spartans');
    // The canvas is as wide, to its height, as the row it frames
    expect((el().querySelector('.team-spartans__stage') as HTMLElement).style.aspectRatio).not.toBe('');
  });

  it('links each name to the player\'s profile', async () => {
    create([grif]);
    await answer({ 1: glb() });

    expect(el().querySelector('.team-spartans__names a')!.getAttribute('href')).toBe('/profile/1');
  });

  it('leaves out players without a 3D Spartan, and those whose Spartan cannot be read', async () => {
    create([grif, sarge, simmons]);
    await answer({ 1: profile({ files: ['neutral-body'] }), 2: glb(), 3: 'missing' });

    expect(names()).toEqual(['Sarge']);
    expect(made.map(m => m.places)).toEqual([1]);
  });

  it('shows nothing, and loads no 3D at all, when nobody on the team has a 3D Spartan', async () => {
    create([grif, sarge]);
    await answer({ 1: profile(), 2: 'missing' });

    expect(el().querySelector('section')).toBeNull();
    expect(made).toEqual([]);
  });

  it('shows nothing for a team without players', async () => {
    create([]);
    await settle();

    expect(el().querySelector('section')).toBeNull();
  });

  it('says it is loading until the first Spartan stands', async () => {
    let release!: () => void;
    const waiting = new Promise<void>(resolve => { release = resolve; });
    const real = factory;
    factory = async (canvas, places, lost) => { await waiting; return real(canvas, places, lost); };
    create([grif]);
    await answer({ 1: glb() });
    expect(el().textContent).toContain('Loading the Spartans');

    release();
    await settle();
    expect(el().textContent).not.toContain('Loading the Spartans');
  });

  it('says so when the browser cannot draw them', async () => {
    factory = async () => { throw new Error('no WebGL'); };
    create([grif]);
    await answer({ 1: glb() });

    expect(el().textContent).toContain('The 3D Spartans cannot be shown here.');
    expect(el().querySelector('canvas')!.classList).toContain('hidden');
  });

  it('leaves the place of a model that cannot be read empty, and stands the rest', async () => {
    fail.add('/api/users/3/spartan/glb');
    create([grif, sarge, simmons]);
    await answer({ 1: glb(), 2: glb(), 3: glb() });

    expect(placed.map(p => p.index)).toEqual([0, 1]);
    expect(el().textContent).not.toContain('cannot be shown');
  });

  it('says so when no model at all can be read', async () => {
    fail.add('/api/users/1/spartan/glb');
    create([grif]);
    await answer({ 1: glb() });

    expect(el().textContent).toContain('The 3D Spartans cannot be shown here.');
  });

  it('lets go of the row for a new roster, and when it goes away', async () => {
    create([grif]);
    await answer({ 1: glb() });

    fixture.componentRef.setInput('players', [grif, sarge]);
    fixture.detectChanges();
    await answer({ 1: glb(), 2: glb() });
    expect(disposed).toBe(1);
    expect(made.map(m => m.places)).toEqual([1, 2]);

    fixture.destroy();
    expect(disposed).toBe(2);
  });

  it('stands no more Spartans once it has gone away while one was loading', async () => {
    let release!: () => void;
    const waiting = new Promise<void>(resolve => { release = resolve; });
    const real = factory;
    factory = async (canvas, places, lost) => {
      const scene = await real(canvas, places, lost);
      return { ...scene, place: async (index, url, clips) => { await waiting; return scene.place(index, url, clips); } };
    };
    create([grif, sarge]);
    await answer({ 1: glb(), 2: glb() });

    fixture.destroy();
    release();
    await new Promise<void>(resolve => setTimeout(resolve));

    // The one in flight finishes; the next is never asked for
    expect(placed).toHaveSize(1);
    expect(disposed).toBe(1);
  });

  it('keeps the row as it is when the team is sent again with the same players', async () => {
    create([grif, sarge]);
    await answer({ 1: glb(), 2: glb() });

    fixture.componentRef.setInput('players', [{ ...grif }, { ...sarge }]);
    fixture.detectChanges();
    await settle();

    http.expectNone(() => true);
    expect(made).toHaveSize(1);
    expect(disposed).toBe(0);
  });

  it('says so, and stands no more, when the browser takes the 3D away', async () => {
    let release!: () => void;
    const waiting = new Promise<void>(resolve => { release = resolve; });
    const real = factory;
    factory = async (canvas, places, lost) => {
      const scene = await real(canvas, places, lost);
      return { ...scene, place: async (index, url, clips) => { await waiting; return scene.place(index, url, clips); } };
    };
    create([grif, sarge]);
    await answer({ 1: glb(), 2: glb() });

    lose();
    release();
    await settle();

    expect(el().textContent).toContain('The 3D Spartans cannot be shown here.');
    expect(placed).toHaveSize(1);
  });

  it('stands no more Spartans once it has gone away while a model that fails was loading', async () => {
    let release!: () => void;
    const waiting = new Promise<void>(resolve => { release = resolve; });
    fail.add('/api/users/1/spartan/glb');
    const real = factory;
    factory = async (canvas, places, lost) => {
      const scene = await real(canvas, places, lost);
      return { ...scene, place: async (index, url, clips) => { await waiting; return scene.place(index, url, clips); } };
    };
    create([grif, sarge]);
    await answer({ 1: glb(), 2: glb() });

    fixture.destroy();
    release();
    await new Promise<void>(resolve => setTimeout(resolve));

    expect(placed).toEqual([]);
  });

  it('names no move under a Spartan standing in a pose instead (its model lacks the move)', async () => {
    factory = async () => ({ place: async () => 'stance', dispose: () => undefined });
    create([grif]);
    await answer({ 1: glb() });

    expect(el().querySelector('.team-spartans__move')).toBeNull();
    expect(el().textContent).not.toContain('stance');
  });

  it('lets go of a row that was made after it went away', async () => {
    let release!: () => void;
    const waiting = new Promise<void>(resolve => { release = resolve; });
    const real = factory;
    factory = async (canvas, places, lost) => { await waiting; return real(canvas, places, lost); };
    create([grif]);
    await answer({ 1: glb() });

    fixture.destroy();
    release();
    await new Promise<void>(resolve => setTimeout(resolve));

    expect(disposed).toBe(1);
    expect(placed).toEqual([]);
  });
});
