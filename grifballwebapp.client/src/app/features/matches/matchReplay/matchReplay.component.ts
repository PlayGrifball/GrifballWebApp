import { isPlatformBrowser } from '@angular/common';
import { afterNextRender, ChangeDetectionStrategy, Component, computed, DestroyRef, effect, ElementRef, inject, Injector, input, PLATFORM_ID, signal, untracked, viewChild } from '@angular/core';
import { SkeletonComponent } from '@shared/skeleton/skeleton.component';
import { readHudColors } from '@shared/charts/hudColors';
import { MatchReplayStore, ReplayUser } from './matchReplay.store';
import { clock, lifeAt, looseBallAt, momentsAt, recentKills, Replay, ReplayCourt, ReplayKill, ReplayPlayer, boardScoreAt, scoreAt } from './replayFile';
import { courtAspect, drawCourt } from './replayCourt';
import { CameraMode, ClipsFile, REPLAY_SCENE, ReplayScene } from './replayScene';
import { onPhone, phoneCopy } from '../../players';
import { WeaponClass } from './replayAnimation';
import { defaultTheaterPreferences, readTheaterPreferences, saveTheaterPreferences, TheaterMap } from './replayPreferences';

/** How fast the replay can play, times real time. */
export const replaySpeeds = [0.5, 1, 2, 4] as const;

/** How far the skip buttons move, in seconds. */
const skipSeconds = 10;
/** How long a kill stays in the feed, in seconds, and how many lines the feed has. */
const feedSeconds = 8;
const feedLines = 5;
/** A Spartan's file still to be loaded: a player's small copy, or (the `last`) their model. */
interface WaitingModel { player: number, url: string, last: boolean }
/** How many Spartans' files are asked for at a time: the next is on its way while one is made ready. */
const spartansAtOnce = 2;
/** How many times a weapon class's clips are asked for while the server says they are not ready, before the theater does without. */
const maxClipTries = 10;

/**
 * How a replay is watched: flat from above; the court in 3D with a figure for each player; or as in the game's theater,
 * with each player's own Spartan.
 */
export type ReplayView = '2d' | '3d' | 'theater';

/** A line of the kill feed: who killed whom, and with what. */
export interface FeedLine {
  tick: number,
  killer: ReplayPlayer | null,
  victim: ReplayPlayer | null,
  weapon: string | null,
}

/** A kill as the feed words it. */
export function feedLine(replay: Replay, kill: ReplayKill): FeedLine {
  const player = (id: number | undefined) => replay.players.find(p => p.id === id) ?? null;
  const own = kill.suicide === true || kill.killer === undefined || kill.killer === kill.victim;
  return { tick: kill.tick, killer: own ? null : player(kill.killer), victim: player(kill.victim), weapon: kill.weapon ?? null };
}

/**
 * A match's 2D replay: the court from above, with every player where the film has them, the ball, and the score as it
 * stood, played back or scrubbed through. Drawn on a canvas from the replay file (the store loads it).
 */
@Component({
  selector: 'app-match-replay',
  imports: [SkeletonComponent],
  templateUrl: './matchReplay.component.html',
  styleUrl: './matchReplay.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [MatchReplayStore],
})
export class MatchReplayComponent {
  private readonly store = inject(MatchReplayStore);
  private readonly destroyRef = inject(DestroyRef);
  private readonly injector = inject(Injector);
  private readonly makeScene = inject(REPLAY_SCENE);

  /** The Waypoint match ID. */
  readonly matchID = input.required<string>();
  /** When the replay was decoded (the match's `replay.decodedAt`): names the file to load. */
  readonly version = input.required<string>();
  /** The two teams' names, the first team's first. */
  readonly teamNames = input<readonly string[]>(['Team 1', 'Team 2']);

  /** The players who have an account, by their Xbox user ID: whose Spartans the theater view shows. */
  readonly users = input<readonly ReplayUser[]>([]);

  /** The court the match was played on, when its map has been read: its goals and where the ball starts are drawn. */
  readonly courtMarks = input<ReplayCourt | null>(null);
  /** The address of the court's 3D model, when its map has one: what the theater view stands the players in. */
  readonly courtModel = input<string | null>(null);

  readonly replay = this.store.replay;
  readonly state = this.store.state;
  readonly speeds = replaySpeeds;

  /** Where playback is, in ticks. */
  readonly tick = signal(0);
  readonly playing = signal(false);
  readonly speed = signal<number>(1);
  readonly names = signal(true);
  readonly trails = signal(true);
  /** The player picked in the list; null for none. */
  readonly selected = signal<number | null>(null);

  /** Flat from above, the court in 3D, or the theater. */
  readonly view = signal<ReplayView>('2d');
  /** How the 3D and theater views' camera is held. */
  readonly camera = signal<CameraMode>('orbit');
  /** Set when the browser took the 3D view's graphics away. */
  readonly sceneLost = signal(false);
  /**
   * Set once the theater lost its graphics with the map's real court in it (a whole map is the heaviest thing it
   * shows): the theater is then made again on the plain court, and says so, rather than not at all.
   */
  readonly courtDropped = signal(false);
  /** Which court the visitor chose for the theater, and whether the Spartans have their team's outline: kept for their next visit. */
  private readonly chosen = isPlatformBrowser(inject(PLATFORM_ID)) ? readTheaterPreferences() : defaultTheaterPreferences;
  readonly map = signal<TheaterMap>(this.chosen.map);
  readonly outlines = signal(this.chosen.outlines);
  /** How many Spartans' models are on their way into the theater view (large files: each takes a while). */
  private readonly spartansArriving = signal(0);
  /** Whether the Spartans are still being looked for, waiting for the court's file, or their models loaded. */
  readonly spartansLoading = computed(() => this.store.spartansLoading() || this.spartansArriving() > 0 || (this.store.spartans().length > 0 && this.courtCame() !== this.scene()));
  /** How many Spartans stand in the theater view. */
  readonly spartansShown = signal(0);

  private readonly court = viewChild<ElementRef<HTMLCanvasElement>>('court');
  /** The 3D view's canvas and the theater's: one each, since a canvas whose scene was let go of has lost its WebGL for good. */
  private readonly stage = viewChild<ElementRef<HTMLCanvasElement>>('stage');
  private readonly theaterStage = viewChild<ElementRef<HTMLCanvasElement>>('theaterStage');
  /** The 3D view's scene, once it is made. */
  private readonly scene = signal<ReplayScene | null>(null);
  /** The scene that has its court's file, or needs none: the line is free for the Spartans' files, which are several times as large. */
  private readonly courtCame = signal<ReplayScene | null>(null);
  /** The scenes already asked to take the first-person clips. */
  private readonly firstPersonAsked = new WeakSet<ReplayScene>();
  /** The canvas's size on the page, in CSS pixels. */
  private readonly size = signal({ width: 0, height: 0 });

  /** The court's shape, which the canvas keeps. */
  readonly aspect = computed(() => { const replay = this.replay(); return replay ? courtAspect(replay) : 4 / 3; });
  /** The match's length and where playback is, in seconds from the match's start: the slider's range and value. */
  readonly duration = computed(() => { const replay = this.replay(); return replay ? (replay.end - replay.start) / replay.tickRate : 0; });
  readonly seconds = computed(() => { const replay = this.replay(); return replay ? Math.max(0, (this.tick() - replay.start) / replay.tickRate) : 0; });
  readonly clock = computed(() => { const replay = this.replay(); return replay ? clock(replay, this.tick()) : '0:00'; });
  readonly length = computed(() => { const replay = this.replay(); return replay ? clock(replay, replay.end) : '0:00'; });
  readonly atEnd = computed(() => { const replay = this.replay(); return !!replay && this.tick() >= replay.end; });

  /** Each team with its score as it stood at this moment, the first team first. */
  readonly sides = computed(() => {
    const replay = this.replay();
    const names = this.teamNames();
    return [0, 1].map(team => ({ team, name: names[team] ?? `Team ${team + 1}`, score: replay ? scoreAt(replay, team, this.tick()) : 0 }));
  });

  /** Every player, with whether they are alive at this moment. */
  readonly roster = computed(() => {
    const replay = this.replay();
    const tick = this.tick();
    return (replay?.players ?? []).map(player => ({ player, alive: lifeAt(player, tick) !== null }));
  });

  /** The last few kills, newest first. */
  readonly feed = computed(() => {
    const replay = this.replay();
    return replay ? recentKills(replay, this.tick(), feedSeconds).slice(0, feedLines).map(kill => feedLine(replay, kill)) : [];
  });

  /** What a screen reader hears of the court: the moment, the score and who is alive. */
  readonly description = computed(() => {
    const [first, second] = this.sides();
    const alive = this.roster().filter(r => r.alive).length;
    return `The court from above at ${this.clock()}: ${first.name} ${first.score}, ${second.name} ${second.score}; ${alive} of ${this.roster().length} players alive.`;
  });

  constructor() {
    this.store.request.use(computed(() => ({ matchID: this.matchID(), version: this.version() })));

    // A replay just loaded starts at the match's first moment, stopped
    effect(() => {
      const replay = this.replay();
      if (!replay) return;
      untracked(() => {
        this.playing.set(false);
        this.tick.set(replay.start);
      });
    });

    // The court, drawn again whenever the moment, the options or the canvas's size change
    effect(() => {
      const replay = this.replay();
      const canvas = this.court()?.nativeElement;
      const { width, height } = this.size();
      const tick = this.tick();
      const options = { names: this.names(), trails: this.trails(), selected: this.selected() };
      const marks = this.courtMarks();
      if (!replay || !canvas || width === 0 || height === 0) return;
      const ratio = globalThis.devicePixelRatio || 1;
      if (canvas.width !== Math.round(width * ratio) || canvas.height !== Math.round(height * ratio)) {
        canvas.width = Math.round(width * ratio);
        canvas.height = Math.round(height * ratio);
      }
      const ctx = canvas.getContext('2d');
      if (ctx) {
        ctx.setTransform(ratio, 0, 0, ratio, 0, 0);
        drawCourt(ctx, width, height, replay, tick, readHudColors(canvas), options, marks);
      }
    });

    // The 3D view: made when it is turned to (three.js loads then), let go of when it is turned from
    effect(onCleanup => {
      const replay = this.replay();
      // The view's own canvas: not there yet just after a turn to the view, and the scene is made once it is
      const canvas = (this.view() === 'theater' ? this.theaterStage() : this.stage())?.nativeElement;
      if (this.view() === '2d' || !replay || !canvas) return;
      let gone = false;
      let made: ReplayScene | null = null;
      void this.makeScene(canvas, replay, this.courtMarks(), readHudColors(canvas), () => this.lost()).then(scene => {
        if (gone) {
          scene.dispose();
          return;
        }
        made = scene;
        this.scene.set(scene);
      }).catch(() => {
        // No WebGL here, or the view's code did not load: say so rather than leave an empty box
        if (!gone) this.sceneLost.set(true);
      });
      onCleanup(() => {
        gone = true;
        this.scene.set(null);
        this.spartansShown.set(0);
        this.spartansArriving.set(0);
        made?.dispose();
      });
    });

    // Everyone where they are at this moment, and the camera as asked
    effect(() => {
      const replay = this.replay();
      const scene = this.scene();
      if (!replay || !scene) return;
      scene.look(this.camera(), this.selected());
      scene.show(momentsAt(replay, this.tick()), looseBallAt(replay, this.tick()), this.tick());
      scene.score([0, 1].map(team => boardScoreAt(replay, team, this.tick())));
    });

    // In the theater, the players' own Spartans, each standing in for its figure as it loads: once the court's file is
    // here, a few at a time. All asked for at once, they and the court would share the line and all be there last.
    // Everyone's small copy comes before anyone's model
    effect(() => {
      const replay = this.replay();
      const scene = this.scene();
      const spartans = this.store.spartans();
      if (!replay || !scene || this.view() !== 'theater' || this.courtCame() !== scene) return;
      const known = spartans.flatMap(spartan => {
        const player = replay.players.find(p => p.xuid === spartan.xuid);
        return player ? [{ player: player.id, spartan }] : [];
      });
      const waiting = [
        ...known.flatMap(({ player, spartan }) => (spartan.first ? [{ player, url: spartan.first, last: false }] : [])),
        ...known.map(({ player, spartan }) => ({ player, url: spartan.url, last: true })),
      ];
      untracked(() => this.spartansArriving.update(n => n + known.length));
      const small = new Map<number, Promise<boolean>>();
      for (let line = 0; line < spartansAtOnce; line++) void this.loadSpartans(scene, waiting, small);
    });

    // In the theater, the game's own clips for the Spartans: the hammer's first (everyone starts with one), then the others
    effect(() => {
      const scene = this.scene();
      if (!scene || this.view() !== 'theater') return;
      void this.loadClips(scene);
    });

    // In the theater through a player's eyes: their own first-person arms, and the game's first-person clips (asked for only
    // once someone is looked through: most visitors never do)
    effect(() => {
      const replay = this.replay();
      const scene = this.scene();
      const player = this.selected();
      if (!replay || !scene || this.view() !== 'theater' || this.camera() !== 'first' || player === null) return;
      const xuid = replay.players.find(p => p.id === player)?.xuid;
      const arms = this.store.spartans().find(s => s.xuid === xuid)?.arms;
      untracked(() => {
        if (!this.firstPersonAsked.has(scene)) {
          this.firstPersonAsked.add(scene);
          void this.loadFirstPersonClips(scene);
        }
        // A player whose render has no arms yet is looked through as before: the camera at their eyes
        if (arms) void scene.arms(player, arms);
      });
    });

    // In the theater, the game's own ball in place of the gold sphere (which stays until it comes, or when it cannot)
    effect(() => {
      const scene = this.scene();
      if (!scene || this.view() !== 'theater') return;
      void this.loadBallModel(scene);
    });

    // In the theater, the map's real court in place of the plain floor: not loaded at all when the visitor chose the plain one
    effect(() => {
      const scene = this.scene();
      const url = this.courtModel();
      if (!scene || this.view() !== 'theater') return;
      const came = () => this.courtCame.set(scene);
      if (!url || this.courtDropped() || this.map() === 'plain') {
        scene.plainCourt();
        came();
      } else {
        // A phone gets the court's phone copy: its pictures already as small as a phone keeps them. One that did not come waits for nothing either
        void scene.court(onPhone() ? phoneCopy(url) : url, came).then(came);
      }
    });

    // The outlines, on every Spartan (those still to come too: the scene keeps the choice)
    effect(() => this.scene()?.outlines(this.outlines()));

    // Playback: each frame moves the moment on by the time since the last one
    effect(onCleanup => {
      const replay = this.replay();
      if (!this.playing() || !replay) return;
      let last = performance.now();
      let frame = 0;
      const advance = (now: number) => {
        const next = Math.min(replay.end, untracked(this.tick) + ((now - last) / 1000) * replay.tickRate * untracked(this.speed));
        last = now;
        this.tick.set(next);
        if (next >= replay.end) {
          this.playing.set(false);
          return;
        }
        frame = requestAnimationFrame(advance);
      };
      frame = requestAnimationFrame(advance);
      onCleanup(() => cancelAnimationFrame(frame));
    });

    // The canvas's size follows the page (never on the server: there is no canvas to measure)
    afterNextRender(() => {
      const observer = new ResizeObserver(entries => {
        const box = entries.at(-1)?.contentRect;
        if (box) this.size.set({ width: box.width, height: box.height });
      });
      const watch = effect(() => {
        const canvas = this.court()?.nativeElement;
        observer.disconnect();
        if (canvas) observer.observe(canvas);
      }, { injector: this.injector });
      this.destroyRef.onDestroy(() => { watch.destroy(); observer.disconnect(); });
    });
  }

  /**
   * Gives a scene each weapon class's clips, asking again (after the wait the server names) for those it has none of
   * yet, for as long as the scene is the one shown: a scene let go of (the view turned from) asks for no more. A class
   * still not ready after maxClipTries asks is left alone (the scene keeps its fallback pose), without a word.
   */
  private async loadClips(scene: ReplayScene): Promise<void> {
    const shown = () => untracked(this.scene) === scene;
    let wanted: ClipsFile[] = ['hammer', 'ball', 'sword', 'shared'];
    for (let tries = 1; wanted.length > 0 && tries <= maxClipTries; tries++) {
      const later: ClipsFile[] = [];
      let wait = 0;
      for (const weapon of wanted) {
        if (!shown()) return;
        const answer = await this.store.clips(weapon);
        if (typeof answer === 'number') {
          later.push(weapon);
          wait = Math.max(wait, answer);
        } else if (answer && shown()) {
          await this.giveClips(scene, weapon, answer);
        }
      }
      wanted = later;
      if (wanted.length > 0 && tries < maxClipTries) await new Promise(resolve => setTimeout(resolve, wait * 1000));
    }
  }

  /**
   * Gives a scene each weapon class's first-person clips as loadClips gives the others: asking again after the server's wait
   * for those not ready, while the scene is the one shown, up to maxClipTries asks.
   */
  private async loadFirstPersonClips(scene: ReplayScene): Promise<void> {
    const shown = () => untracked(this.scene) === scene;
    let wanted: WeaponClass[] = ['hammer', 'ball', 'sword'];
    for (let tries = 1; wanted.length > 0 && tries <= maxClipTries; tries++) {
      const later: WeaponClass[] = [];
      let wait = 0;
      for (const weapon of wanted) {
        if (!shown()) return;
        const answer = await this.store.firstPersonClips(weapon);
        if (typeof answer === 'number') {
          later.push(weapon);
          wait = Math.max(wait, answer);
        } else if (answer && shown()) {
          const url = URL.createObjectURL(answer);
          try {
            await scene.firstPersonAnimations(weapon, url);
          } finally {
            URL.revokeObjectURL(url);
          }
        }
      }
      wanted = later;
      if (wanted.length > 0 && tries < maxClipTries) await new Promise(resolve => setTimeout(resolve, wait * 1000));
    }
  }

  /** Gives a scene the game's ball model, asking again (after the wait the server names) while it is not ready, as the clips are asked for. */
  private async loadBallModel(scene: ReplayScene): Promise<void> {
    for (let tries = 1; tries <= maxClipTries; tries++) {
      if (untracked(this.scene) !== scene) return;
      const answer = await this.store.ballModel();
      if (typeof answer !== 'number') {
        if (answer && untracked(this.scene) === scene) await this.giveBallModel(scene, answer);
        return;
      }
      if (tries < maxClipTries) await new Promise(resolve => setTimeout(resolve, answer * 1000));
    }
  }

  /**
   * Loads the next of the `waiting` models into a scene until none is left, or the scene has gone: the small copies, then the
   * models, the picked player's before the others' of their kind. A player's model waits for their small copy, which would
   * else take its place.
   */
  private async loadSpartans(scene: ReplayScene, waiting: WaitingModel[], small: Map<number, Promise<boolean>>): Promise<void> {
    while (waiting.length > 0) {
      const picked = waiting.findIndex(model => model.player === untracked(this.selected) && model.last === waiting[0].last);
      const [{ player, url, last }] = waiting.splice(Math.max(picked, 0), 1);
      const before = await small.get(player) ?? false;
      if (untracked(this.scene) !== scene) return;
      const coming = scene.spartan(player, url);
      if (!last) small.set(player, coming);
      const shown = await coming;
      // A scene since let go of has had its counts cleared
      if (untracked(this.scene) !== scene) return;
      if (last) this.spartansArriving.update(n => n - 1);
      if (shown && !before) this.spartansShown.update(n => n + 1);
    }
  }

  /** Hands a scene the ball model, by an address of its own for as long as the scene reads it. */
  private async giveBallModel(scene: ReplayScene, file: Blob): Promise<void> {
    const url = URL.createObjectURL(file);
    try {
      await scene.ballModel(url);
    } finally {
      URL.revokeObjectURL(url);
    }
  }

  /** Hands a scene a file of clips, by an address of its own for as long as the scene reads it. */
  private async giveClips(scene: ReplayScene, weapon: ClipsFile, file: Blob): Promise<void> {
    const url = URL.createObjectURL(file);
    try {
      await scene.animations(weapon, url);
    } finally {
      URL.revokeObjectURL(url);
    }
  }

  /** Plays, pauses, or plays again from the start when the replay has run out. */
  togglePlay(): void {
    const replay = this.replay();
    if (!replay) return;
    if (!this.playing() && this.atEnd())
      this.tick.set(replay.start);
    this.playing.update(playing => !playing);
  }

  /** Moves playback to `seconds` into the match. */
  seek(seconds: number): void {
    const replay = this.replay();
    if (!replay || !Number.isFinite(seconds)) return;
    this.tick.set(Math.min(replay.end, Math.max(replay.start, replay.start + seconds * replay.tickRate)));
  }

  /** The slider moved. */
  onSeek(event: Event): void {
    this.seek(Number((event.target as HTMLInputElement).value));
  }

  skip(direction: 1 | -1): void {
    this.seek(this.seconds() + direction * skipSeconds);
  }

  /**
   * The browser took the view's graphics away. The first time that happens to the theater with the real court in it,
   * the theater is made again without the court (on a new canvas: the lost one is done for); otherwise it says so.
   */
  private lost(): void {
    this.sceneLost.set(true);
    if (this.view() !== 'theater' || !this.courtModel() || this.map() === 'plain' || this.courtDropped()) return;
    this.courtDropped.set(true);
    setTimeout(() => this.sceneLost.set(false));
  }

  /** Turns to a view. The theater looks for the players' own Spartans (large files: only once it is turned to). */
  show(view: ReplayView): void {
    this.sceneLost.set(false);
    this.view.set(view);
    if (view === 'theater')
      this.store.spartanUsers.use(this.users);
  }

  /** Chooses the map's real court or the plain one for the theater, and keeps the choice. */
  chooseMap(map: TheaterMap): void {
    this.map.set(map);
    saveTheaterPreferences({ map, outlines: this.outlines() });
  }

  /** Shows or hides the Spartans' team outlines, and keeps the choice. */
  chooseOutlines(on: boolean): void {
    this.outlines.set(on);
    saveTheaterPreferences({ map: this.map(), outlines: on });
  }

  /** Picks a player (drawn larger, with their name), or lets go of the one picked. */
  select(player: number): void {
    this.selected.update(selected => selected === player ? null : player);
  }
}
