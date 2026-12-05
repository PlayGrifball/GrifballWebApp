import { ChangeDetectionStrategy, Component, computed, effect, ElementRef, inject, input, signal, untracked, viewChild } from '@angular/core';
import { RouterLink } from '@angular/router';
import { LINEUP_HEIGHT, LINEUP_MIN_PLACES, LINEUP_SCENE, LineupScene, lineupWidth } from './lineupScene';
import { LineupPlayer, LineupSpartan, TeamSpartansStore } from './teamSpartans.store';

/** The moves the row is given out of, each Spartan its own while there are enough (clip names in the renders). */
export const LINEUP_MOVES: readonly string[] = ['Floss', 'Twerk', 'Dab', 'Clap', 'Wave', 'Teabag', 'Salute', 'Nod', 'Impatient'];

/** Each place's move: the moves shuffled, then over again for a row longer than the list. */
export const dealMoves = (places: number, random: () => number = Math.random): string[] => {
  const deck = [...LINEUP_MOVES];
  for (let i = deck.length - 1; i > 0; i--) {
    const j = Math.floor(random() * (i + 1));
    [deck[i], deck[j]] = [deck[j], deck[i]];
  }
  return Array.from({ length: places }, (_, i) => deck[i % deck.length]);
};

/**
 * A team's Spartans in 3D, standing side by side (captains in the middle), each doing its own move: no turning, no
 * dragging. Nothing shows when none of the players has a 3D Spartan.
 */
@Component({
  selector: 'app-team-spartans',
  imports: [RouterLink],
  templateUrl: './teamSpartans.component.html',
  styleUrl: './teamSpartans.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [TeamSpartansStore],
})
export class TeamSpartansComponent {
  private readonly store = inject(TeamSpartansStore);
  private readonly createScene = inject(LINEUP_SCENE);
  private readonly canvas = viewChild<ElementRef<HTMLCanvasElement>>('canvas');

  readonly players = input.required<readonly LineupPlayer[]>();
  readonly teamName = input('The team');

  readonly lineup = this.store.lineup;
  /** The canvas is as wide, to its height, as the row it frames: each place is one column of the names under it. */
  readonly aspect = computed(() => `${lineupWidth(this.lineup().length)} / ${LINEUP_HEIGHT}`);
  /** The share of the canvas's width the places take: all of it from LINEUP_MIN_PLACES on, the middle before. */
  readonly namesWidth = computed(() => `${100 * this.lineup().length / Math.max(this.lineup().length, LINEUP_MIN_PLACES)}%`);
  /** loading until the first Spartan stands; unavailable when the browser cannot draw them (no WebGL). */
  readonly state = signal<'loading' | 'ready' | 'unavailable'>('loading');
  /** The move each place's Spartan is doing, once it stands. */
  readonly moves = signal<readonly (string | null)[]>([]);

  constructor() {
    this.store.players.use(this.players);
    // A new roster (or the page going away) lets go of the row shown, and of one still being made
    effect(onCleanup => {
      const lineup = this.lineup();
      const canvas = this.canvas()?.nativeElement;
      if (!canvas || lineup.length === 0) return;
      let current = true;
      let scene: LineupScene | null = null;
      onCleanup(() => {
        current = false;
        scene?.dispose();
        scene = null;
      });
      untracked(() => {
        this.state.set('loading');
        this.moves.set(lineup.map(() => null));
      });
      void this.stand(canvas, lineup, () => current, made => { scene = made; });
    });
  }

  /** Makes the scene, then stands the Spartans one after another, each showing as soon as its model has loaded. */
  private async stand(canvas: HTMLCanvasElement, lineup: readonly LineupSpartan[], current: () => boolean, made: (scene: LineupScene) => void): Promise<void> {
    let scene: LineupScene;
    try {
      scene = await this.createScene(canvas, lineup.length);
    } catch {
      if (current()) this.state.set('unavailable');
      return;
    }
    if (!current()) {
      scene.dispose();
      return;
    }
    made(scene);
    const moves = dealMoves(lineup.length);
    for (const [i, spartan] of lineup.entries()) {
      let clip: string | null;
      try {
        clip = await scene.place(i, spartan.url, [moves[i], 'stance', 'neutral']);
      } catch {
        // A model that cannot be read leaves its place empty; the rest still stand
        continue;
      }
      if (!current()) return;
      this.state.set('ready');
      this.moves.update(m => m.map((move, j) => j === i ? clip : move));
    }
    if (current() && this.state() === 'loading') this.state.set('unavailable');
  }
}
