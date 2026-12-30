import { isPlatformBrowser } from '@angular/common';
import { computed, effect, inject, Injectable, PLATFORM_ID, signal, untracked } from '@angular/core';
import { MatchReplayStore } from './matchReplay.store';
import { beforeEvent, eventsOf, eventText, feedLine, ReplayEvent, stopFrom, stopsOf } from './replayEvents';
import { clock, lifeAt, recentKills, scoreAt } from './replayFile';
import { LightName, OwnLight, ownLights } from './gameOwnLight';
import { cameras, PlayerCommand } from './replayKeys';
import { defaultTheaterPreferences, readTheaterPreferences, saveTheaterPreferences, TheaterMap } from './replayPreferences';
import type { CameraMode, ReplayScene } from './replayScene';

/** How fast the replay can play, times real time. */
export const replaySpeeds = [0.25, 0.5, 1, 2, 4] as const;
/** How fast it runs while a key is held to rewind or fast forward. */
export const scanSpeed = 8;

/** How long a kill stays in the feed, in seconds, and how many lines the feed has. */
const feedSeconds = 8;
const feedLines = 5;
/** A step of the picture, in ticks: a thirtieth of a second. */
const stepTicks = 2;
/** How long the player says something for (a speed picked, an event jumped to), in milliseconds. */
const saysFor = 2500;

/**
 * How a replay is watched: flat from above; the court in 3D with a figure for each player; or as in the game's theater,
 * with each player's own Spartan.
 */
export type ReplayView = '2d' | '3d' | 'theater';

/**
 * The replay as it is being watched: the moment, whether and how fast it plays, whom the camera is with and what else the
 * visitor chose. One per viewer (matchReplay.component.ts provides it), shared by its parts on the page and in full screen.
 */
@Injectable()
export class ReplayPlayback {
  readonly replay = inject(MatchReplayStore).replay;
  /** The two teams' names, the first team's first (the viewer hands them over). */
  readonly teamNames = signal<readonly string[]>([]);

  /** Where playback is, in ticks. */
  readonly tick = signal(0);
  readonly playing = signal(false);
  readonly speed = signal<number>(1);
  /** A key held to run through the match: forward (1) or back (-1), whether or not it plays; 0 for none. */
  readonly scanning = signal<-1 | 0 | 1>(0);
  readonly names = signal(true);
  /** Whether a recorded clip has the score, the kills and the medals in it. */
  readonly clipHud = signal(true);
  readonly trails = signal(true);
  /** The player picked in the list; null for none. */
  readonly selected = signal<number | null>(null);
  /** Flat from above, the court in 3D, or the theater. */
  readonly view = signal<ReplayView>('2d');
  /** How the 3D and theater views' camera is held. */
  readonly camera = signal<CameraMode>('orbit');
  /** The free camera was last turned to by a clip, not by the visitor: their mouse stays theirs. */
  takenByClip = false;

  /** The choices kept for the visitor's next visit: the theater's court, the Spartans' outlines, what the event buttons stop at, and whether it sounds. */
  private readonly chosen = signal(isPlatformBrowser(inject(PLATFORM_ID)) ? readTheaterPreferences() : defaultTheaterPreferences);
  readonly map = computed(() => this.chosen().map);
  readonly outlines = computed(() => this.chosen().outlines);
  readonly eventChoice = computed(() => this.chosen().events);
  readonly sound = computed(() => this.chosen().sound);

  /** The light on the theater's court: the game's, or a ready-made one, which `ownLight` (null for the game's) is changed from. For this visit alone. */
  readonly light = signal<LightName>('game');
  readonly ownLight = signal<OwnLight | null>(null);
  /** Whether light is there to be chosen: on the map's own court, seen or not. */
  readonly lights = computed(() => this.view() === 'theater' && this.map() !== 'plain');
  /** What poses them: the 3D view's scene, while there is one. */
  readonly posable = signal<Pick<ReplayScene, 'handles' | 'bend' | 'posed' | 'unpose'> | null>(null);
  /** Whether a Spartan is being posed by hand: only while the film stands. */
  private readonly asksPose = signal(false);
  readonly posing = computed(() => this.asksPose() && this.view() === 'theater' && !this.playing() && this.scanning() === 0);

  /** What is on its way or missing in the theater, in a few words; empty when all is there. */
  readonly notice = signal('');
  /** What the player says for a moment: a speed picked, an event jumped to. */
  readonly says = signal('');
  private saying: ReturnType<typeof setTimeout> | undefined;

  /** The match's length and where playback is, in seconds from the match's start: the slider's range and value. */
  readonly duration = computed(() => { const replay = this.replay(); return replay ? (replay.end - replay.start) / replay.tickRate : 0; });
  readonly seconds = computed(() => { const replay = this.replay(); return replay ? Math.max(0, (this.tick() - replay.start) / replay.tickRate) : 0; });
  readonly clock = computed(() => { const replay = this.replay(); return replay ? clock(replay, this.tick()) : '0:00'; });
  readonly length = computed(() => { const replay = this.replay(); return replay ? clock(replay, replay.end) : '0:00'; });
  readonly atEnd = computed(() => { const replay = this.replay(); return !!replay && this.tick() >= replay.end; });

  /** What the film is doing, in words. */
  readonly doing = computed(() => {
    if (this.scanning() !== 0) return `${this.scanning() > 0 ? 'Fast forward' : 'Rewind'} ${scanSpeed}×`;
    if (!this.playing()) return 'Paused';
    const speed = this.speed();
    if (speed === 1) return 'Playing';
    return `${speed < 1 ? 'Slow motion' : 'Playing'} ${speed}×`;
  });

  /** Every player, with whether they are alive at this moment. */
  readonly roster = computed(() => {
    const replay = this.replay();
    const tick = this.tick();
    return (replay?.players ?? []).map(player => ({ player, alive: lifeAt(player, tick) !== null }));
  });
  /** Each team with its score as it stood at this moment, and who of it is alive, the first team first. */
  readonly sides = computed(() => {
    const replay = this.replay();
    const names = this.teamNames();
    return [0, 1].map(team => ({
      team,
      name: names[team] ?? `Team ${team + 1}`,
      score: replay ? scoreAt(replay, team, this.tick()) : 0,
      players: this.roster().filter(entry => entry.player.team === team),
    }));
  });
  /** The player picked, and whether they are alive; undefined for none. */
  readonly watched = computed(() => this.roster().find(entry => entry.player.id === this.selected()));

  /** The last few kills, newest first. */
  readonly feed = computed(() => {
    const replay = this.replay();
    return replay ? recentKills(replay, this.tick(), feedSeconds).slice(0, feedLines).map(kill => feedLine(replay, kill)) : [];
  });

  /** Every death and goal of the match, in order. */
  readonly events = computed(() => { const replay = this.replay(); return replay ? eventsOf(replay) : []; });
  /** Those the previous and next buttons stop at. */
  private readonly stops = computed(() => stopsOf(this.events(), this.eventChoice(), this.replay()?.tickRate ?? 1));

  constructor() {
    // A replay just loaded starts at the match's first moment, stopped
    effect(() => {
      const replay = this.replay();
      if (!replay) return;
      untracked(() => {
        this.playing.set(false);
        this.tick.set(replay.start);
      });
    });

    // Playback: each frame moves the moment on by the time since the last one
    effect(onCleanup => {
      const replay = this.replay();
      const scanning = this.scanning();
      if ((!this.playing() && scanning === 0) || !replay) return;
      let last = performance.now();
      let frame = 0;
      const advance = (now: number) => {
        const rate = scanning === 0 ? untracked(this.speed) : scanning * scanSpeed;
        const next = Math.min(replay.end, Math.max(replay.start, untracked(this.tick) + ((now - last) / 1000) * replay.tickRate * rate));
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
  }

  /** Plays, pauses, or plays again from the start when the replay has run out. */
  togglePlay(): void {
    const replay = this.replay();
    if (!replay) return;
    if (!this.playing() && this.atEnd())
      this.tick.set(replay.start);
    this.asksPose.set(false);
    this.playing.update(playing => !playing);
  }

  /** Moves playback to `seconds` into the match. */
  seek(seconds: number): void {
    const replay = this.replay();
    if (!replay || !Number.isFinite(seconds)) return;
    this.tick.set(Math.min(replay.end, Math.max(replay.start, replay.start + seconds * replay.tickRate)));
  }

  /** Moves playback by so many seconds. */
  skip(seconds: number): void {
    this.seek(this.seconds() + seconds);
  }

  /** Stops, and moves on (or back) by a step of the picture. */
  step(direction: 1 | -1): void {
    this.playing.set(false);
    this.skip((direction * stepTicks) / (this.replay()?.tickRate ?? 60));
  }

  /** Goes to a little before an event, and says what is coming. */
  jumpTo(event: ReplayEvent): void {
    const replay = this.replay();
    if (!replay) return;
    this.tick.set(beforeEvent(replay, event));
    this.say(eventText(event, this.sides().map(side => side.name)));
  }

  /** Goes to the next event of those chosen, or to the previous one. */
  jump(direction: 1 | -1): void {
    const replay = this.replay();
    if (!replay) return;
    const event = stopFrom(replay, this.stops(), this.tick(), direction);
    if (event) {
      this.jumpTo(event);
      return;
    }
    const kind = this.eventChoice() === 'goals' ? 'goals' : 'events';
    this.say(`No ${direction > 0 ? 'more' : 'earlier'} ${kind}`);
  }

  chooseEvents(events: 'goals' | 'all'): void {
    this.keep({ events });
    this.say(events === 'goals' ? 'Events: goals' : 'Events: goals and deaths');
  }

  /** The next speed up or down. */
  changeSpeed(direction: 1 | -1): void {
    const at = replaySpeeds.findIndex(speed => speed === this.speed());
    this.speed.set(replaySpeeds[Math.max(0, Math.min(replaySpeeds.length - 1, at + direction))]);
    this.say(`Speed ${this.speed()}×`);
  }

  /** Holds the camera another way. One that stays with a player has one to stay with: the first alive when nobody is picked. */
  hold(camera: CameraMode): void {
    this.camera.set(camera);
    if (this.selected() === null && !['orbit', 'top', 'free'].includes(camera))
      this.selectSomeone();
    this.say(`Camera: ${cameras.find(({ mode }) => mode === camera)?.name}`);
  }

  /** Has the camera's player be the first alive. */
  private selectSomeone(): void {
    this.selected.set((this.roster().find(entry => entry.alive) ?? this.roster().at(0))?.player.id ?? null);
  }

  /** Picks a player (drawn larger, with their name), or lets go of the one picked. */
  select(player: number): void {
    this.selected.update(selected => selected === player ? null : player);
  }

  /** Goes on to the next player in the list, or back to the previous one, and has the camera with them. */
  changePlayer(direction: 1 | -1): void {
    const players = this.roster().map(entry => entry.player);
    if (players.length === 0) return;
    const at = players.findIndex(player => player.id === this.selected());
    // From nobody: the first, or the last
    const from = at < 0 && direction < 0 ? 0 : at;
    const next = players.at((from + direction) % players.length)!;
    this.selected.set(next.id);
    if (this.view() !== '2d' && ['orbit', 'top', 'free'].includes(this.camera())) this.camera.set('third');
    this.say(next.name);
  }

  chooseMap(map: TheaterMap): void {
    this.keep({ map });
  }

  chooseLight(name: LightName): void {
    this.light.set(name);
    this.ownLight.set(name === 'game' ? null : ownLights[name]);
  }

  /** Changes the light from what it is: its own from now on. */
  changeLight(change: Partial<OwnLight>): void {
    this.ownLight.update(light => (light ? { ...light, ...change } : light));
  }

  /** Stops the film to pose whoever is picked by hand (the first alive for nobody), from a camera that can be turned about them; or ends that. */
  pose(on: boolean): void {
    this.asksPose.set(on);
    if (!on) return;
    this.playing.set(false);
    this.scanning.set(0);
    if (this.watched()?.alive !== true) this.selectSomeone();
    if (this.camera() !== 'free') this.camera.set('follow');
    this.say('Drag the dots to pose. Playing on ends it');
  }

  chooseOutlines(outlines: boolean): void {
    this.keep({ outlines });
  }

  chooseSound(sound: boolean): void {
    this.keep({ sound });
  }

  private keep(choice: Partial<ReturnType<typeof readTheaterPreferences>>): void {
    this.chosen.update(chosen => ({ ...chosen, ...choice }));
    saveTheaterPreferences(this.chosen());
  }

  /** Says something for a moment. */
  say(words: string): void {
    this.says.set(words);
    clearTimeout(this.saying);
    this.saying = setTimeout(() => this.says.set(''), saysFor);
  }

  /** Does what a key or a gamepad's button asks of the film, the camera and the players; false for what is the screen's own (full screen, the interface, the help). */
  run(command: PlayerCommand): boolean {
    const does = this.commands[command];
    does?.();
    return does !== undefined;
  }

  private readonly commands: Partial<Record<PlayerCommand, () => void>> = {
    play: () => this.togglePlay(),
    stepBack: () => this.step(-1),
    stepForward: () => this.step(1),
    previousEvent: () => this.jump(-1),
    nextEvent: () => this.jump(1),
    eventChoice: () => this.chooseEvents(this.eventChoice() === 'goals' ? 'all' : 'goals'),
    slower: () => this.changeSpeed(-1),
    faster: () => this.changeSpeed(1),
    previousPlayer: () => this.changePlayer(-1),
    nextPlayer: () => this.changePlayer(1),
    nextCamera: () => this.holdNext(),
    outlines: () => this.toggleOutlines(),
    pose: () => { if (this.view() === 'theater') this.pose(!this.posing()); },
    sound: () => this.toggleSound(),
    ...Object.fromEntries(cameras.map(({ mode }) => [mode, () => { if (this.view() !== '2d') this.hold(mode); }])),
  };

  private holdNext(): void {
    if (this.view() === '2d') return;
    const at = cameras.findIndex(({ mode }) => mode === this.camera());
    this.hold(cameras[(at + 1) % cameras.length].mode);
  }

  private toggleSound(): void {
    if (this.view() === '2d') return;
    this.chooseSound(!this.sound());
    this.say(`Sound ${this.sound() ? 'on' : 'off'}`);
  }

  private toggleOutlines(): void {
    if (this.view() !== 'theater') return;
    this.chooseOutlines(!this.outlines());
    this.say(`Outlines ${this.outlines() ? 'on' : 'off'}`);
  }
}
