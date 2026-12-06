import { DatePipe, NgTemplateOutlet } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, inject, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { LateLeagueQueueComponent } from './lateLeagueQueue/lateLeagueQueue.component';
import { LateLeagueLowPriorityComponent } from './lateLeagueLowPriority/lateLeagueLowPriority.component';
import { LateLeagueStaffMatchesComponent } from './lateLeagueStaffMatches/lateLeagueStaffMatches.component';
import { LateLeagueStaffQueueComponent } from './lateLeagueStaffQueue/lateLeagueStaffQueue.component';
import { LateLeaguePlayerToolsComponent } from './lateLeaguePlayerTools/lateLeaguePlayerTools.component';
import { AccountService } from '@core/auth/account.service';
import { LateLeagueEventsComponent } from './lateLeagueEvents/lateLeagueEvents.component';
import type { MatchmakingLadderRankDto, MatchmakingPlayerStatDto } from '@api/models';
import { ChartComponent } from '@shared/charts/chart.component';
import { LateLeagueActivityComponent } from './lateLeagueActivity/lateLeagueActivity.component';
import { ladderOption, ladderTiers, tierOf } from './lateLeagueCharts';
import { LateLeagueStore } from './lateLeague.store';
import { SkeletonComponent } from '@shared/skeleton/skeleton.component';
import { SourceButtonComponent } from '@shared/sourceButton/sourceButton.component';

/**
 * Late League: the Discord queue's matchmaking, random skill-matched sides every game, so no teams, standings or
 * champions. Without a season (/late-league) it shows the queue's players as it is played now, then the archive's
 * Late League seasons; with one (/late-league/:matchmakingSeasonID) that season's players and its ladder.
 */
@Component({
  selector: 'app-late-league',
  imports: [RouterLink, DatePipe, NgTemplateOutlet, LateLeagueQueueComponent, LateLeagueLowPriorityComponent, LateLeagueEventsComponent, LateLeagueStaffMatchesComponent, LateLeagueStaffQueueComponent, LateLeaguePlayerToolsComponent, SkeletonComponent, SourceButtonComponent, ChartComponent, LateLeagueActivityComponent],
  templateUrl: './lateLeague.component.html',
  styleUrl: './lateLeague.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [LateLeagueStore],
})
export class LateLeagueComponent {
  private readonly store = inject(LateLeagueStore);
  private readonly account = inject(AccountService);
  /** Commissioners and sysadmins: they see the staff panels (matches, queue, players, low priority), and use them. */
  readonly isStaff = computed(() => this.account.isEventOrganizer() || this.account.isSysAdmin());
  /** The route's season; none for Late League as a whole. */
  readonly matchmakingSeasonID = input<string | undefined>(undefined);

  /** The route's season, if it names one (null: none). */
  private readonly seasonID = computed(() => {
    const id = Number(this.matchmakingSeasonID());
    return id > 0 ? id : null;
  });

  readonly queue = this.store.queue;
  readonly seasons = this.store.seasons;
  readonly detail = this.store.detail;
  /** The season's ladder by league, for its chart. */
  readonly tiers = computed(() => ladderTiers(this.detail()?.ladder ?? []));
  /** The signed-in player's league on the ladder, marked on its chart. */
  private readonly myTier = computed(() => tierOf(this.detail()?.ladder.find(r => r.userID === this.account.personID())?.league ?? null));
  readonly ladderChart = computed(() => this.tiers().length > 1 ? ladderOption(this.tiers(), this.myTier()) : null);
  readonly ladderLabel = computed(() => 'Players by league on the ladder, lowest first: ' + this.tiers().map(t => `${t.tier} ${t.players}`).join(', ')
    + (this.myTier() ? `. You finished in ${this.myTier()}.` : ''));
  /** What the page shows has loaded, or failed to. */
  readonly loaded = this.store.loaded;

  constructor() {
    this.store.seasonID.use(this.seasonID);
  }

  /** Some of the players' games were decided by vote or by staff: the table says what those count for. */
  anyByVote(players: MatchmakingPlayerStatDto[]): boolean {
    return players.some(p => p.gamesDecidedByVote > 0);
  }

  /** A ladder row's league with its rank, where the sheet keeps them apart ("Gold", 2: "Gold 2"); "-" for none. */
  leagueOf(r: MatchmakingLadderRankDto): string {
    const league = r.league ?? '';
    // The later sheets write the rank into the league ("Gold 2", "Placements (1/3)")
    const rank = r.rank == null || /\d\)?$/.test(league) ? '' : String(r.rank);
    return [league, rank].filter(Boolean).join(' ') || '-';
  }

  /** A streak signed as the sheet means it: +3 a win streak, -2 a losing one; "-" for none. */
  streakOf(r: MatchmakingLadderRankDto): string {
    if (r.streak == null) return '-';
    return r.streak > 0 ? `+${r.streak}` : `${r.streak}`;
  }
}
