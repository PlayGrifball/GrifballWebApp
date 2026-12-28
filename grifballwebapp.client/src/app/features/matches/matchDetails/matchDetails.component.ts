import { DatePipe, DecimalPipe } from '@angular/common';
import { ProfilePictureComponent } from '@shared/profilePicture/profilePicture.component';
import { ChangeDetectionStrategy, Component, computed, inject, input } from '@angular/core';
import { RouterModule } from '@angular/router';
import { ToDatePipe } from '@shared/toDate.pipe';
import { SkeletonComponent } from '@shared/skeleton/skeleton.component';
import { describePage, pageDate, PageDescription } from '@shared/pageMeta';
import { formatSeconds, MatchDetailsDto, MatchDetailsTeamDto } from './matchDetailsDto';
import { MatchDetailsStore } from './matchDetails.store';
import { ChartComponent } from '@shared/charts/chart.component';
import { describeSides, headToHeadOption, matchSideStats } from '../matchCharts';
import { SourceButtonComponent } from '@shared/sourceButton/sourceButton.component';
import { MatchReplayComponent } from '../matchReplay/matchReplay.component';
import { MatchBlendComponent } from '../matchBlend/matchBlend.component';
import { AccountService } from '@core/auth/account.service';

/** A team's name on the page: its season team's, or Infinite's side when the game was not reported. */
export function teamName(team: MatchDetailsTeamDto): string {
  return team.seasonTeamName ?? `Team ${team.teamID + 1}`;
}

/**
 * The match as search results and link previews show it: the score, then where it was played and when
 * ("Red Rampage 5–3 Team 2"; "Autumn Brawl, game 2 of best of 3: Red Rampage beat Team 2 5–3 on Oct 30, 2026. …").
 */
export function describeMatch(match: MatchDetailsDto): PageDescription {
  const [first, second] = match.teams;
  if (!first || !second)
    return { title: 'Match Details' };
  const score = `${teamName(first)} ${first.score}–${second.score} ${teamName(second)}`;
  let where = 'Halo Infinite Grifball match';
  if (match.seasonMatch)
    where = `${match.seasonMatch.seasonName}, game ${match.seasonMatch.gameNumber} of best of ${match.seasonMatch.bestOf}`;
  const secondWon = second.outcome === 'Won' && first.outcome !== 'Won';
  const winner = secondWon ? second : first;
  const loser = secondWon ? first : second;
  let result = score;
  if (winner.outcome === 'Won')
    result = `${teamName(winner)} beat ${teamName(loser)} ${winner.score}–${loser.score}`;
  const date = pageDate(match.startTime);
  if (date)
    result = `${result} on ${date}`;
  return {
    title: score,
    description: `${where}: ${result}. Every player's goals, kills, deaths and medals.`,
  };
}

/**
 * One Halo Infinite match by its Waypoint match ID: both teams' scores, every player's full stat line
 * and the medals they earned. Linked from the season match page's reported and possible games.
 */
@Component({
  selector: 'app-match-details',
  imports: [ProfilePictureComponent, RouterModule, DatePipe, DecimalPipe, ToDatePipe, SkeletonComponent, SourceButtonComponent, ChartComponent, MatchReplayComponent, MatchBlendComponent],
  templateUrl: './matchDetails.component.html',
  styleUrl: './matchDetails.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [MatchDetailsStore],
})
export class MatchDetailsComponent {
  private readonly store = inject(MatchDetailsStore);
  private readonly account = inject(AccountService);

  /** The Waypoint match ID (the route's :matchID). */
  readonly matchID = input.required<string>();

  readonly details = this.store.details;
  readonly state = this.store.state;

  /** Commissioners and sysadmins may have the match made into a Blender file. */
  readonly isStaff = computed(() => this.account.isEventOrganizer() || this.account.isSysAdmin());

  /** The two sides for the scoreboard, in team ID order: the first team on the left (blue in the game), the second on the right (red). */
  readonly sides = computed(() => this.details()?.teams ?? []);
  /** The sides' names, in team ID order: what the replay calls its two teams. */
  readonly sideNames = computed(() => this.sides().map(teamName));
  /** The players with an account on the site, by Xbox user ID: whose Spartans the replay's 3D view can show. */
  readonly replayUsers = computed(() => this.sides().flatMap(team => team.players)
    .flatMap(player => player.userID == null ? [] : [{ xuid: String(player.xboxUserID), userID: player.userID }]));
  /** Where the 3D model of the court the match was played on is, once the map has one: the replay's theater view shows it. */
  readonly courtModel = computed(() => {
    const replay = this.details()?.replay;
    return replay?.hasCourtModel && replay.mapAssetID && replay.mapVersionID
      ? `/api/maps/${replay.mapAssetID}/${replay.mapVersionID}/court-model`
      : null;
  });
  /** The two teams head to head, stat by stat, and in words: a match of two teams only. */
  readonly headToHead = computed(() => {
    const teams = this.details()?.teams;
    if (teams?.length !== 2) return null;
    const [first, second] = teams;
    const stats = matchSideStats(first.players, second.players);
    return {
      option: headToHeadOption(stats, teamName(first), teamName(second), true),
      label: describeSides('Head to head', stats, teamName(first), teamName(second)),
    };
  });

  readonly teamName = teamName;
  readonly formatSeconds = formatSeconds;

  constructor() {
    this.store.matchID.use(this.matchID);
    describePage(() => {
      const details = this.details();
      return details ? describeMatch(details) : null;
    });
  }
}
