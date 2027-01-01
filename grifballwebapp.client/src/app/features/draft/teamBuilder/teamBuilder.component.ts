import { MatIconModule } from '@angular/material/icon';
import { MatListModule } from '@angular/material/list';
import { ChangeDetectionStrategy, Component, computed, effect, inject, input, numberAttribute, signal, untracked } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { catchError, of } from 'rxjs';
import { RouterLink } from '@angular/router';
import type { TeamResponseDto } from '@api/models';
import type { BidDraftDto, BidTeamDto, CaptainDto, TeamsPlayerDto } from '@api/models';
import { DndDropEvent, DndModule } from 'ngx-drag-drop';
import { GrabbedPlayer, GrabbedThing, GrabbedThingTypes } from './personStatus';
import { AccountService } from '@core/auth/account.service';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { SeasonSummaryService, SeasonTabsComponent } from '../../league';
import { DraftHelperComponent } from '../draftHelper/draftHelper.component';
import { BidDraftComponent } from '../bidDraft/bidDraft.component';
import { BidDraftStore } from '../bidDraft/bidDraft.store';
import { TeamBuilderStore } from './teamBuilder.store';
import { DraftPresenceStore } from './draftPresence.store';
import { AppLog } from '@core/telemetry/appLog';
import { SkeletonComponent } from '@shared/skeleton/skeleton.component';
import { SourceButtonComponent } from '@shared/sourceButton/sourceButton.component';

@Component({
    selector: 'app-team-builder',
    imports: [
        SeasonTabsComponent,
        DndModule,
        MatListModule,
        MatIconModule,
        MatButtonModule,
        MatCardModule,
        RouterLink,
        DraftHelperComponent,
        BidDraftComponent,
        SkeletonComponent,
        SourceButtonComponent,
    ],
    templateUrl: './teamBuilder.component.html',
    styleUrl: './teamBuilder.component.scss',
    changeDetection: ChangeDetectionStrategy.OnPush,
    providers: [TeamBuilderStore, DraftPresenceStore],
    // ngx-drag-drop takes its placeholders (dndPlaceholderRef) out of the DOM, so the browser's DOM
    // no longer matches what the server drew: the browser draws this page again instead of taking
    // the server's over (the rest of the page, the header with the user, still is).
    host: { ngSkipHydration: 'true', '(document:dragover)': 'onDragOverElsewhere($event)' },
})
export class TeamBuilderComponent {
  private readonly log = inject(AppLog);
  /** The draft: loaded, kept up to date, and changed a move at a time. */
  readonly store = inject(TeamBuilderStore);
  accountService = inject(AccountService);
  /** Who else is on the board, and what they are dragging. */
  readonly presence = inject(DraftPresenceStore);

  /** The :seasonID of the route (0: the current season). Angular keeps this page when only it changes, so a new one
   * loads that season's draft in place of the one shown. */
  readonly seasonID = input.required({ transform: (value: unknown) => numberAttribute(value, 0) });
  /** The season shown: the route's, or the current season's ID once known. */
  protected readonly shownSeasonID = this.store.shownSeasonID;
  private readonly summaries = inject(SeasonSummaryService);
  /** The season's summary, only for whether it has published rules (the Rules tab); none while it loads or if it fails. */
  private readonly summary = rxResource({
    params: () => this.shownSeasonID() || undefined,
    stream: ({ params }) => this.summaries.get(params).pipe(catchError(() => of(null))),
  });
  protected readonly showRules = computed(() => this.summary.hasValue() && this.summary.value()?.hasRules === true);
  /** The draft as the helper's suggestions depend on it (the lock, each team's captain, order and roster, the pool): the helper
   * loads again when it changes (a pick made, undone or moved, the order or the lock changed). */
  protected readonly draftKey = computed(() => [
    this.captainLocked(),
    this.teams().map(t => `${t.captain.personID}@${t.captain.order}:${t.players.map(p => p.personID).join(',')}`).join(';'),
    this.playerPool().map(p => p.personID).join(','),
  ].join('|'));
  /** Whether the draft is in: the helper waits for it, so it loads once with it, not first with an empty one. */
  protected readonly draftLoaded = this.store.loaded;
  /** The draft is in, or failed to load: the skeletons go either way. */
  protected readonly draftSettled = this.store.settled;
  readonly captainLocked = this.store.captainLocked;
  /** The draft is over: the board only shows the teams; rosters are changed on the team page. */
  readonly draftOver = this.store.draftOver;
  readonly ending = this.store.ending;
  readonly teams = this.store.teams;
  readonly playerPool = this.store.playerPool;
  /** The season's bid draft, where the page has one (DraftBoardComponent provides it). */
  private readonly bids = inject(BidDraftStore, { optional: true });
  /** The bid draft's board; null for a season drafted in turns. */
  readonly bidDraft = computed(() => this.bids?.board() ?? null);
  /** The players are up for bids: no one is on deck, and the pool is the bid draft's list. */
  readonly bidding = computed(() => this.bidDraft()?.stage === 'Bidding');
  /** The players of a bid draft are bid on or picked: they come before the teams. */
  readonly playersFirst = computed(() => this.bidding() || this.bidDraft()?.stage === 'PickingTheRest');
  /** Whose pick it is; a bid draft's is the server's to say (the fewest players first, then the most money left, then the captains' order). */
  readonly onDeck = computed<CaptainDto | null>(() => {
    const bids = this.bidDraft();
    return bids ? this.teams().find(t => t.captain.personID === bids.onDeckCaptainID)?.captain ?? null : this.store.onDeck();
  });

  private grabbedThing: GrabbedThing = GrabbedThing.AvailablePlayer;

  readonly statusText = computed(() => {
    if (this.draftOver())
      return "The draft is over";
    // If there are no teams then it is no ones turn yet
    if (this.teams().length === 0)
      return "No Teams Added";
    if (this.playerPool().length === 0)
      return "Player pool is empty";
    const onDeck = this.onDeck();
    if (onDeck)
      return onDeck.name + " is on deck";
    if (this.bidding())
      return "The players are up for bids";
    const bids = this.bidDraft();
    if (bids?.stage === 'Over')
      return "The draft is over";
    return bids && this.underWay(bids) ? "The draft is paused until the captains are locked" : "The draft starts once the captains are locked";
  });

  /** A bid draft that has begun: a player has a bid or was bought, or the bidding has ended. */
  private underWay(bids: BidDraftDto): boolean {
    return bids.biddingEnded || bids.teams.some(t => t.bidsOut > 0 || t.spent > 0);
  }

  /** The drag data for each pick (team and player), built once per change instead of per render. */
  readonly draggedPicks = computed(() => new Map(this.teams().flatMap(team =>
    team.players.map(player => [player.personID, this.createDraggedPlayer(player, team)] as const))));

  /** Others' drags, each with the names of what is dragged and where, as this board has them. */
  readonly remoteDrags = computed(() => {
    const teams = this.teams();
    const people = new Map([
      ...this.playerPool().map(p => [p.personID, p.name] as const),
      ...teams.flatMap(t => [[t.captain.personID, t.captain.name] as const, ...t.players.map(p => [p.personID, p.name] as const)]),
    ]);
    const teamName = (captainID: number | null) => teams.find(t => t.captain.personID === captainID)?.teamName;
    return this.presence.drags().map(({ connectionID, name, drag }) => ({
      connectionID,
      name,
      what: (drag.isTeam ? teamName(drag.personID) : people.get(drag.personID)) ?? 'someone',
      over: drag.overPool ? 'the draft pool' : teamName(drag.overCaptainID),
    }));
  });

  public GrabbedThing: typeof GrabbedThing = GrabbedThing;

  /** The viewer's own drag under way: what it is, and where that was when it started. */
  private readonly grabbed = signal<{ personID: number, place: string } | null>(null);

  constructor() {
    effect(() => {
      const seasonID = this.seasonID();
      untracked(() => this.store.show(seasonID));
    });
    effect(() => {
      const route = this.seasonID();
      const shown = this.shownSeasonID();
      untracked(() => this.presence.show(route, shown));
    });
    effect(() => {
      const shown = this.shownSeasonID();
      untracked(() => this.bids?.open(shown));
    });
    // A reload or a refused save can take the dragged element away, and then no dragend comes: what moved is no longer dragged
    effect(() => {
      const grabbed = this.grabbed();
      if (grabbed !== null && this.placeOf(grabbed.personID) !== grabbed.place)
        untracked(() => this.stopShowingDrag());
    });
  }

  /** Loads the draft from the server again. */
  load(): void {
    this.store.load();
  }

  lockCaptainsButtonClicked(): void {
    this.store.toggleCaptainLock();
  }

  /** A captain's money in a bid draft; none for a season drafted in turns. */
  money(teamID: number): BidTeamDto | undefined {
    return this.bids?.teams().get(teamID);
  }

  /** Staff end the bidding, or open it again. */
  endBidding(ended: boolean): void {
    this.bids?.endBidding(ended);
  }

  onDragStart(item: GrabbedThingTypes, event: DragEvent, kind: GrabbedThing) {
    this.grabbedThing = kind;
    this.store.dragStarted();
    const isTeam = kind === GrabbedThing.Team;
    // The others see only a move that could be made (the server checks again)
    if (!this.accountService.isEventOrganizer() && (isTeam || !this.isMyPick()))
      return;
    const personID = isTeam ? (item as TeamResponseDto).captain.personID : (item as TeamsPlayerDto).personID;
    this.presence.start(isTeam, personID);
    this.grabbed.set({ personID, place: this.placeOf(personID) });
  }

  /** A drag over nothing that would take it (every zone that does prevents the default): over nothing, for the others too. */
  onDragOverElsewhere(event: DragEvent): void {
    if (!event.defaultPrevented)
      this.presence.over(null, false);
  }

  /** Where a person is on the board: in the pool, captain of a team, on one, or gone. */
  private placeOf(personID: number): string {
    if (this.playerPool().some(p => p.personID === personID))
      return 'pool';
    for (const team of this.teams()) {
      if (team.captain.personID === personID)
        return 'captain';
      if (team.players.some(p => p.personID === personID))
        return `team ${team.captain.personID}`;
    }
    return 'gone';
  }

  private stopShowingDrag(): void {
    this.grabbed.set(null);
    this.presence.end();
  }

  private isMyPick(): boolean {
    const onDeck = this.onDeck();
    return onDeck !== null && onDeck.personID === this.accountService.personID();
  }

  /** A drag ended (dropped or not): a reload that waited for it goes ahead, after any save. */
  onDragEnd(): void {
    this.stopShowingDrag();
    this.store.dragEnded();
  }

  private static isDrop(event: DndDropEvent): boolean {
    return event.dropEffect === 'copy' || event.dropEffect === 'move';
  }

  /** A pool player dropped on the teams list becomes a captain; a team dropped there is re-sorted. */
  onDropInTeam(event: DndDropEvent) {
    if (!TeamBuilderComponent.isDrop(event))
      return;

    const index = event.index ?? this.teams().length;

    // AvailablePlayer -> Team = New team created
    if (this.grabbedThing === GrabbedThing.AvailablePlayer) {
      const player = this.MapToPlayer(event.data, this.grabbedThing);
      this.store.addCaptain(player, this.MapToTeam(player, GrabbedThing.AvailablePlayer).teamName, index);
    }
    // Team -> Team = Resort team
    else {
      const team = this.MapToTeam(event.data, this.grabbedThing);
      this.store.resortTeam(team.captain.personID, index);
    }
  }

  createDraggedPlayer(player: TeamsPlayerDto, team: TeamResponseDto): GrabbedPlayer {
    return {
      team: team,
      player: player,
    };
  }

  /** Pool players can be reordered; a pick dropped here is undrafted; a team dropped here is disbanded. */
  onDropInPool(event: DndDropEvent) {
    if (!TeamBuilderComponent.isDrop(event))
      return;

    const index = event.index ?? this.playerPool().length;

    // AvailablePlayer -> AvailablePlayer = only the order changes, the backend does not care
    if (this.grabbedThing === GrabbedThing.AvailablePlayer) {
      const player = this.MapToPlayer(event.data, this.grabbedThing);
      this.store.movePoolPlayer(player.personID, index);
    }
    // Player -> AvailablePlayer = Player is now available
    else if (this.grabbedThing === GrabbedThing.Player) {
      const grabbedPlayer = event.data as GrabbedPlayer;
      this.store.undraft(grabbedPlayer.team.captain.personID, grabbedPlayer.player.personID, index);
    }
    // Team -> AvailablePlayer = the captain and their picks are available again
    else if (this.grabbedThing === GrabbedThing.Team) {
      const team = event.data as TeamResponseDto;
      this.store.disband(team.captain.personID, index);
    }
    else {
      this.log.warn('Draft: unexpected item dropped in the pool: ' + this.grabbedThing);
    }
  }

  /** A pool player or another pick dropped on a team's picks. */
  onDropPickInTeam(event: DndDropEvent, team?: TeamResponseDto) {
    if (!team)
      return;
    if (!TeamBuilderComponent.isDrop(event))
      return;

    const captainID = team.captain.personID;
    if (this.grabbedThing === GrabbedThing.Player) {
      const grabbedPlayer = event.data as GrabbedPlayer;
      this.store.movePick(grabbedPlayer.team.captain.personID, captainID, grabbedPlayer.player.personID, event.index, team.captain.name);
    }
    else {
      // The server always adds a pick as the team's last round, so the drop position is ignored.
      const picked = this.MapToPlayer(event.data, this.grabbedThing);
      this.store.pick(captainID, picked.personID, team.captain.name);
    }
  }

  /** The pool player a drag carries (drag data is a copy made by ngx-drag-drop). */
  MapToPlayer(data: unknown, t: GrabbedThing): TeamsPlayerDto {
    if (t === GrabbedThing.AvailablePlayer) {
      return { ...(data as TeamsPlayerDto), round: null, pick: null };
    } else {
      this.log.debug('Draft: the dragged item is not a player', data);
      throw new Error('Unable to map to player');
    }
  }

  /** The team a drag carries, or the new team a pool player would captain. */
  MapToTeam(data: unknown, t: GrabbedThing): TeamResponseDto {
    if (t === GrabbedThing.AvailablePlayer) {
      const player = data as TeamsPlayerDto;
      return { teamID: 0, teamName: player.name + "'s Team", captain: { name: player.name, personID: player.personID, order: null, region: null }, players: [] };
    } else if (t === GrabbedThing.Team) {
      return data as TeamResponseDto;
    } else {
      this.log.debug('Draft: the dragged item is not a team', data);
      throw new Error('Unable to map to team');
    }
  }

  DisableDraggingTeams(): boolean {
    // return true if CaptainsLocked or missing EventManager role

    if (this.draftOver())
      return true;
    if (this.captainLocked())
      return true;
    if (!this.accountService.isEventOrganizer())
      return true;
    
    return false;
  }

  DisableDraggingPlayerFromTeam(): boolean {
    if (this.draftOver())
      return true;
    // Only event organizer can drag players from team 
    return !this.accountService.isEventOrganizer();
  }

  DisableDraggingPlayerToTeam(teamDto: TeamResponseDto): boolean {
    if (this.draftOver())
      return true;
    // Eent organizer can drag players to team whenever
    if (this.accountService.isEventOrganizer()) {
      return false;
    }

    const currentCaptain = this.onDeck();
    if (currentCaptain === null) {
      return true;
    }
    else {
      const isMyTurn = currentCaptain.personID === this.accountService.personID();
      if (!isMyTurn) {
        return true; // Disable when it is not your turn
      }

      return teamDto.captain.personID !== currentCaptain.personID;
    }
  }

  DisableDraggingPlayerFromPool(playerDto: TeamsPlayerDto): boolean {
    // Should only be true if has EventManager, OR has Player role & is captain & is their turn to pick, or the draft is over
    return this.draftOver();
  }

}
