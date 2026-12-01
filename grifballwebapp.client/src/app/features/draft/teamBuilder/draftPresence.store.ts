import { computed, DestroyRef, inject, Injectable, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import type { DraftDrag, DraftDragSeen, PresencePage } from '@api/models';
import { LiveService, type DraftDragMessage } from '@core/live/live.service';

/** How often a drag under way is said again: a viewer who just arrived sees it, and nobody's expires. */
export const DRAG_REPEAT_MS = 3000;
/** How long another's drag is shown without being said again: its end was missed (a lost connection). */
export const DRAG_EXPIRES_MS = 10000;

/**
 * Who is on a draft board with the viewer, and the drags under way there: others' as they come over the live hub, and the
 * viewer's own, said to it. Nothing of it is saved. One per page (the component provides it).
 */
@Injectable()
export class DraftPresenceStore {
  private readonly live = inject(LiveService);

  /** The season shown. */
  private readonly seasonID = signal(0);

  /** Others' drags by connection. */
  private readonly remote = signal<ReadonlyMap<string, DraftDragSeen>>(new Map());
  private readonly expiries = new Map<string, ReturnType<typeof setTimeout>>();

  /** The viewer's own drag under way. */
  private own: DraftDrag | null = null;
  private repeat?: ReturnType<typeof setInterval>;

  /** Others' drags on the board shown. */
  readonly drags = computed(() => [...this.remote().values()].filter(d => d.seasonID === this.seasonID()));
  /** What they are dragging: whole teams by captain, and players. */
  readonly dragged = computed(() => ({
    teams: new Set(this.drags().filter(d => d.drag.isTeam).map(d => d.drag.personID)),
    players: new Set(this.drags().filter(d => !d.drag.isTeam).map(d => d.drag.personID)),
  }));
  /** The teams (by captain) someone is dragging over. */
  readonly targets = computed(() => new Set(this.drags().flatMap(d => d.drag.overCaptainID === null ? [] : [d.drag.overCaptainID])));
  /** Whether someone is dragging over the draft pool. */
  readonly overPool = computed(() => this.drags().some(d => d.drag.overPool));

  /**
   * Who is on this page now, the viewer too, as the site's footer counts them; null until known (and for the board of a
   * season not announced yet, which the footer doesn't name).
   */
  readonly viewers = computed<PresencePage | null>(() => {
    const path = `/season/${this.seasonID()}/draft`;
    return this.live.presence()?.pages.find(p => p.path.toLowerCase() === path) ?? null;
  });

  constructor() {
    this.live.draftDrags.pipe(takeUntilDestroyed()).subscribe(message => this.take(message));
    inject(DestroyRef).onDestroy(() => {
      this.end();
      this.expiries.forEach(clearTimeout);
    });
  }

  /**
   * The board shown: the route's season and the one it stands for. A drag of the viewer's on another is over. A route
   * that names no season (0: the current one) is said again as that season's, so its viewers are listed together.
   */
  show(routeSeasonID: number, seasonID: number): void {
    if (seasonID !== this.seasonID())
      this.end();
    this.seasonID.set(seasonID);
    if (routeSeasonID === 0 && seasonID > 0)
      this.live.viewing(`/season/${seasonID}/draft`);
  }

  /** The viewer started dragging a team (by its captain) or a player. */
  start(isTeam: boolean, personID: number): void {
    this.end();
    this.own = { isTeam, personID, overCaptainID: null, overPool: false };
    this.say();
    this.repeat = setInterval(() => this.say(), DRAG_REPEAT_MS);
  }

  /** The viewer's drag is over a team (by its captain), the pool, or neither: said when that changes. */
  over(overCaptainID: number | null, overPool: boolean): void {
    if (this.own === null || (this.own.overCaptainID === overCaptainID && this.own.overPool === overPool))
      return;
    this.own = { ...this.own, overCaptainID, overPool };
    this.say();
  }

  /** The viewer's drag is over, dropped or not. */
  end(): void {
    if (this.own === null)
      return;
    this.own = null;
    clearInterval(this.repeat);
    this.live.dragEnded();
  }

  private say(): void {
    if (this.own !== null)
      this.live.dragging(this.seasonID(), this.own);
  }

  private take(message: DraftDragMessage): void {
    const connectionID = 'seen' in message ? message.seen.connectionID : message.ended;
    clearTimeout(this.expiries.get(connectionID));
    this.expiries.delete(connectionID);
    if ('seen' in message)
      this.expiries.set(connectionID, setTimeout(() => this.take({ ended: connectionID }), DRAG_EXPIRES_MS));
    this.remote.update(drags => {
      const next = new Map(drags);
      if ('seen' in message)
        next.set(connectionID, message.seen);
      else
        next.delete(connectionID);
      return next;
    });
  }
}
