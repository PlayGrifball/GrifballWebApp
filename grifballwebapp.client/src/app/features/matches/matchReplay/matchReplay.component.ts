import { afterNextRender, ChangeDetectionStrategy, Component, computed, DestroyRef, effect, ElementRef, inject, Injector, input, signal, untracked, viewChild } from '@angular/core';
import { SkeletonComponent } from '@shared/skeleton/skeleton.component';
import { readHudColors } from '@shared/charts/hudColors';
import { MatchReplayStore, ReplayUser } from './matchReplay.store';
import { boardScoreAt, looseBallAt, momentsAt, Replay, ReplayCourt } from './replayFile';
import { courtAspect, drawCourt, teamHues } from './replayCourt';
import { ClipsFile, REPLAY_SCENE, ReplayScene } from './replayScene';
import { onPhone, phoneCopy } from '../../players';
import { WeaponClass } from './replayAnimation';
import { ReplayChoicesComponent } from './replayChoices.component';
import { ReplayClipCanvas } from './replayClipCanvas';
import { ReplayClips } from './replayClips';
import { ReplayClipsComponent } from './replayClips.component';
import { ReplayFeedComponent } from './replayFeed.component';
import { ReplayHearing } from './replayHearing';
import { ReplayFlight } from './replayFlight';
import { ReplayIconComponent } from './replayIcon.component';
import { ReplayLightComponent } from './replayLight.component';
import { ReplayPlayback, ReplayView } from './replayPlayback';
import { ReplayMedalFeed } from './replayMedalFeed';
import { ReplayRosterComponent } from './replayRoster.component';
import { ReplayStageComponent } from './replayStage.component';
import { hasThrusters } from './replayThruster';
import { ReplayTimelineComponent } from './replayTimeline.component';
import { ReplayTransportComponent } from './replayTransport.component';

/** Whether the visitor asked for less motion (never known on the server, which moves nothing). */
const prefersStill = () => typeof matchMedia === 'function' && matchMedia('(prefers-reduced-motion: reduce)').matches;

/** A Spartan's file still to be loaded: a player's small copy, or (the `last`) their model. */
interface WaitingModel { player: number, url: string, last: boolean }
/** How many Spartans' files are asked for at a time: the next is on its way while one is made ready. */
const spartansAtOnce = 2;
/** The longest (milliseconds) the court's file waits for everyone's small copy: on a slow line those not begun by then come after it. */
export const seatsMs = 3000;
/** How many times a weapon class's clips are asked for while the server says they are not ready, before the theater does without. */
const maxClipTries = 10;

/**
 * A match's 2D replay: the court from above, with every player where the film has them, the ball, and the score as it
 * stood, played back or scrubbed through. Drawn on a canvas from the replay file (the store loads it).
 */
@Component({
  selector: 'app-match-replay',
  imports: [SkeletonComponent, ReplayChoicesComponent, ReplayClipsComponent, ReplayFeedComponent, ReplayIconComponent, ReplayLightComponent, ReplayRosterComponent, ReplayStageComponent, ReplayTimelineComponent, ReplayTransportComponent],
  templateUrl: './matchReplay.component.html',
  styleUrl: './matchReplay.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  // The two teams' colors for all of the player's parts, from the one place that says whose is whose
  host: {
    '[style.--team-first]': '`var(--hud-${teamHues[0]})`',
    '[style.--team-first-text]': '`var(--hud-${teamHues[0]}-text)`',
    '[style.--team-second]': '`var(--hud-${teamHues[1]})`',
    '[style.--team-second-text]': '`var(--hud-${teamHues[1]}-text)`',
  },
  providers: [MatchReplayStore, ReplayPlayback, ReplayHearing, ReplayMedalFeed, ReplayClipCanvas, ReplayClips, { provide: ReplayFlight, useFactory: () => new ReplayFlight(!prefersStill()) }],
})
export class MatchReplayComponent {
  protected readonly teamHues = teamHues;
  private readonly store = inject(MatchReplayStore);
  private readonly playback = inject(ReplayPlayback);
  private readonly flight = inject(ReplayFlight);
  private readonly clips = inject(ReplayClips);
  private readonly hearing = inject(ReplayHearing);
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

  readonly tick = this.playback.tick;
  readonly names = this.playback.names;
  readonly trails = this.playback.trails;
  readonly selected = this.playback.selected;
  readonly view = this.playback.view;
  readonly camera = this.playback.camera;
  readonly map = this.playback.map;
  readonly outlines = this.playback.outlines;
  readonly lights = this.playback.lights;
  /** The map's own court is not wanted. (Left out of the picture it is: its light is on the players.) */
  private readonly plain = computed(() => this.map() === 'plain');
  readonly sides = this.playback.sides;
  readonly roster = this.playback.roster;
  readonly clock = this.playback.clock;
  readonly length = this.playback.length;
  /** Set when the browser took the 3D view's graphics away. */
  readonly sceneLost = signal(false);
  /**
   * Set once the theater lost its graphics with the map's real court in it (a whole map is the heaviest thing it
   * shows): the theater is then made again on the plain court, and says so, rather than not at all.
   */
  readonly courtDropped = signal(false);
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
  /** The scene that has everyone's small copy, or has waited long enough for them: they play on the plain court, and the line is free for the court's file. */
  private readonly seated = signal<ReplayScene | null>(null);
  /** Whether each player's small copy came, for the model that takes its place. */
  private readonly small = new WeakMap<ReplayScene, Map<number, Promise<boolean>>>();
  /** What each scene's Spartans wear, once it is asked for (dressed). */
  private readonly worn = new WeakMap<ReplayScene, Promise<void>>();
  /** The small copies a scene's court did not wait for. */
  private readonly late = new WeakMap<ReplayScene, WaitingModel[]>();
  /** The scenes already asked to take the first-person clips. */
  private readonly firstPersonAsked = new WeakSet<ReplayScene>();
  /** The canvas's size on the page, in CSS pixels. */
  private readonly size = signal({ width: 0, height: 0 });

  /** The replay's players whose Spartans are known. */
  private readonly known = computed(() => {
    const players = this.replay()?.players ?? [];
    return this.store.spartans().flatMap(spartan => {
      const player = players.find(p => p.xuid === spartan.xuid);
      return player ? [{ player: player.id, spartan }] : [];
    });
  });

  /** The court's shape, which the canvas keeps. */
  readonly aspect = computed(() => { const replay = this.replay(); return replay ? courtAspect(replay) : 4 / 3; });
  /** What the theater tells of its Spartans. */
  readonly spartansTold = computed(() => (this.spartansLoading() ? 'Loading the players\' Spartans…' : `${this.spartansShown()} of ${this.roster().length} players shown as their Spartan`));

  /** What a screen reader hears of the court: the moment, the score and who is alive. */
  readonly description = computed(() => {
    const [first, second] = this.sides();
    const alive = this.roster().filter(r => r.alive).length;
    return `The court from above at ${this.clock()}: ${first.name} ${first.score}, ${second.name} ${second.score}; ${alive} of ${this.roster().length} players alive.`;
  });

  constructor() {
    this.store.request.use(computed(() => ({ matchID: this.matchID(), version: this.version() })));

    effect(() => this.playback.teamNames.set(this.teamNames()));
    // Turned to from the menus in full screen too
    effect(() => {
      const view = this.view();
      untracked(() => this.turnedTo(view));
    });
    effect(() => this.playback.notice.set(this.view() === 'theater' && this.spartansLoading() ? this.spartansTold() : ''));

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
        scene.flight(this.flight);
        this.scene.set(scene);
        this.clips.stage.set({ scene, canvas });
        this.playback.posable.set(scene);
        this.hearing.court.set(this.courtMarks());
        this.hearing.scene.set(scene);
      }).catch(() => {
        // No WebGL here, or the view's code did not load: say so rather than leave an empty box
        if (!gone) this.sceneLost.set(true);
      });
      onCleanup(() => {
        gone = true;
        this.scene.set(null);
        this.clips.stage.set(null);
        this.playback.posable.set(null);
        this.hearing.scene.set(null);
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
      scene.names(this.names());
      scene.show(momentsAt(replay, this.tick()), looseBallAt(replay, this.tick()), this.tick());
      scene.score([0, 1].map(team => boardScoreAt(replay, team, this.tick())));
    });

    // In the theater, the players' own Spartans, each standing in for its figure as it loads. Everyone's small copy comes
    // first, onto the plain court: there is a match to watch while the court's file, by far the largest, is on its way
    effect(onCleanup => {
      const scene = this.scene();
      if (!scene || this.view() !== 'theater' || this.store.spartansLoading()) return;
      const waiting = this.known().flatMap(({ player, spartan }) => (spartan.first ? [{ player, url: spartan.first, last: false }] : []));
      const seated = () => this.seated.set(scene);
      if (waiting.length === 0) {
        seated();
        return;
      }
      const enough = setTimeout(() => {
        this.late.set(scene, waiting.splice(0));
        seated();
      }, seatsMs);
      onCleanup(() => { clearTimeout(enough); });
      void this.dressed(scene).then(() => Promise.all(Array.from({ length: spartansAtOnce }, () => this.loadSpartans(scene, waiting)))).then(() => {
        clearTimeout(enough);
        seated();
      });
    });

    // Then their models, once the court's file is here, a few at a time. All asked for at once, they and the court would
    // share the line and all be there last
    effect(() => {
      const scene = this.scene();
      if (!scene || this.view() !== 'theater' || this.courtCame() !== scene) return;
      const models = this.known().map(({ player, spartan }) => ({ player, url: spartan.url, last: true })), waiting = [...this.late.get(scene) ?? [], ...models];
      this.late.delete(scene);
      untracked(() => this.spartansArriving.update(n => n + models.length));
      void this.dressed(scene).then(() => { for (let line = 0; line < spartansAtOnce; line++) void this.loadSpartans(scene, waiting); });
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
      if (!url || this.courtDropped() || this.plain()) {
        scene.plainCourt();
        came();
      } else if (this.seated() === scene) {
        // A phone gets the court's phone copy: its pictures already as small as a phone keeps them. One that did not come waits for nothing either
        void scene.court(onPhone() ? phoneCopy(url) : url, came).then(came);
      }
    });

    // The outlines, on every Spartan (those still to come too: the scene keeps the choice), the court's light, and whether the map is seen
    effect(() => this.scene()?.outlines(this.outlines()));
    effect(() => this.scene()?.light(this.playback.lights() ? this.playback.ownLight() : null));
    effect(() => this.scene()?.hideMap(this.view() === 'theater' && this.map() === 'none'));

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
  private async loadSpartans(scene: ReplayScene, waiting: WaitingModel[]): Promise<void> {
    const small = this.small.get(scene) ?? new Map<number, Promise<boolean>>();
    this.small.set(scene, small);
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

  /** What a scene's Spartans wear, asked for once, before the first of them comes: a small file, and without it they come as they are. */
  private dressed(scene: ReplayScene): Promise<void> {
    const replay = untracked(this.replay), asked = this.worn.get(scene) ?? (replay ? this.loadThruster(scene, replay) : Promise.resolve());
    this.worn.set(scene, asked);
    return asked;
  }

  /** Gives a scene the Thruster its Spartans wear, in a match where everybody has one and when the server has it. */
  private async loadThruster(scene: ReplayScene, replay: Replay): Promise<void> {
    const file = hasThrusters(replay) ? await this.store.thruster() : null;
    if (!file || untracked(this.scene) !== scene) return;
    const url = URL.createObjectURL(file);
    try {
      await scene.thruster(url);
    } finally {
      URL.revokeObjectURL(url);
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

  /** Turns to a view; to the one shown again after its graphics were lost. */
  show(view: ReplayView): void {
    this.view.set(view);
    this.turnedTo(view);
  }

  /** The theater looks for the players' own Spartans (large files: only once it is turned to). */
  private turnedTo(view: ReplayView): void {
    this.sceneLost.set(false);
    if (view === 'theater')
      this.store.spartanUsers.use(this.users);
  }
}
