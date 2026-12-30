import { afterRenderEffect, ChangeDetectionStrategy, Component, computed, DestroyRef, ElementRef, inject, input, numberAttribute, OnInit, viewChild } from '@angular/core';
import { RouterModule } from '@angular/router';
import { StandingsRaceComponent } from './standingsRace/standingsRace.component';
import { ScheduleListComponent } from "./scheduleList/scheduleList.component";
import { PlayoffBracketComponent } from './playoffBracket/playoffBracket.component';
import { TeamStandingsComponent } from './teamStandings/teamStandings.component';
import { SeasonTabsComponent } from './seasonTabs/seasonTabs.component';
import { SeasonThisWeekComponent } from './seasonThisWeek/seasonThisWeek.component';
import { seasonPhaseSteps, signupsOpen } from '@shared/seasonEvents';
import { grifballEra } from '@shared/eras';
import { pageNow } from '@shared/pageNow';
import { BackfilledBannerComponent, DataNoticeComponent } from '@shared/dataNotice/dataNotice.component';
import { SeasonPhaseBarComponent } from '@shared/seasonPhaseBar/seasonPhaseBar.component';
import { missing } from './seasonSummary';
import type { SeasonSummaryDto } from '@api/models';
import { seasonFormatLabel } from '@shared/seasonFormats';
import { fromRequiredApiDate } from '@shared/apiDates';
import { SeasonChampionsComponent } from './seasonChampions/seasonChampions.component';
import { SeasonAwardsComponent } from './seasonAwards/seasonAwards.component';
import { SeasonDraftAwardsComponent } from './seasonAwards/seasonDraftAwards.component';
import { SeasonPlayerStatsComponent } from './seasonPlayerStats/seasonPlayerStats.component';
import { type LeaderboardMetric, METRIC_MAP, type StatPhase } from './seasonPlayerStats/seasonLeaderboard';
import { VodListComponent } from '@shared/vodList/vodList.component';
import { SkeletonComponent } from '@shared/skeleton/skeleton.component';
import { SeasonStore } from './season.store';
import { describePage, pageDate, PageDescription, plural } from '@shared/pageMeta';
import { SourceButtonComponent } from '@shared/sourceButton/sourceButton.component';

/** How long a Full table arrival keeps the table in view while the page above it loads. */
const FOLLOW_MS = 5000;

/** The sections shown on the season page itself (the other tabs are their own pages). */
export type SeasonView = 'overview' | 'schedule' | 'bracket';

/** The season as search results and link previews show it: its name, league, dates, size and champions. */
export function describeSeason(season: SeasonSummaryDto): PageDescription {
  const title = season.division ? `${season.seasonName} – ${season.division}` : season.seasonName;
  const start = pageDate(fromRequiredApiDate(season.start));
  const end = pageDate(fromRequiredApiDate(season.end));
  const facts = [
    season.signupCount ? plural(season.signupCount, 'player') : null,
    season.matchCount ? plural(season.matchCount, 'match', 'matches') : null,
    season.hasEnded ? describeChampions(season.champions) : null,
  ].filter(f => f);
  let summary = `${season.leagueName} Grifball season`;
  if (start && end)
    summary = `${summary}, ${start} to ${end}`;
  if (facts.length)
    summary = `${summary}: ${facts.join(', ')}`;
  return {
    title,
    description: `${summary}. Standings, schedule, brackets and stats.`,
    // /season/0 is the current season: its canonical address is the season's own
    path: `/season/${season.seasonID}`,
  };
}

/** The season's champions: the one team, or each tier's with its tier (not "A and B", which reads as a shared title). */
function describeChampions(champions: SeasonSummaryDto['champions']): string | null {
  if (champions.length === 0)
    return null;
  if (champions.length === 1)
    return `won by ${champions[0].teamName}`;
  return champions.map(c => `${c.tier} champions ${c.teamName}`).join(', ');
}

@Component({
    selector: 'app-season',
    templateUrl: './season.component.html',
    styleUrl: './season.component.scss',
    imports: [StandingsRaceComponent, 
        RouterModule,
        ScheduleListComponent,
        PlayoffBracketComponent,
        TeamStandingsComponent,
        SeasonTabsComponent,
        SeasonThisWeekComponent,
        BackfilledBannerComponent,
        DataNoticeComponent,
        SeasonPhaseBarComponent,
        SeasonChampionsComponent,
        SeasonAwardsComponent,
        SeasonDraftAwardsComponent,
        SeasonPlayerStatsComponent,
        VodListComponent,
        SkeletonComponent,
        SourceButtonComponent,
    ],
    changeDetection: ChangeDetectionStrategy.OnPush,
    providers: [SeasonStore],
})
export class SeasonComponent implements OnInit {
  private readonly store = inject(SeasonStore);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
  private stopFollowing: (() => void) | null = null;

  /** The ?tab= query parameter. */
  readonly tab = input<string | null | undefined>();
  /** Optional ?rankBy= query parameter passed from a Season Leaderboard card. */
  readonly rankBy = input<string | null | undefined>();
  readonly rankByMetric = computed<LeaderboardMetric | null>(() => {
    const m = this.rankBy() as LeaderboardMetric | null | undefined;
    return m && METRIC_MAP.has(m) ? m : null;
  });
  /** Optional ?phase= query parameter passed from a Season Leaderboard card. */
  readonly phase = input<string | null | undefined>();
  readonly initialPhase = computed<StatPhase | null>(() => {
    const p = this.phase();
    return p === 'all' || p === 'regular' || p === 'playoffs' ? p : null;
  });
  private readonly seasonPlayersSection = viewChild<ElementRef<HTMLElement>>('seasonPlayersSection');
  private scrolledForRankBy: string | null = null;
  readonly view = computed<SeasonView>(() => {
    const tab = this.tab();
    return tab === 'schedule' || tab === 'bracket' ? tab : 'overview';
  });
  readonly kicker = computed(() => ({ overview: 'Season overview', schedule: 'Regular season', bracket: 'Playoffs' })[this.view()]);

  /** The :seasonID of the route (0: the current season). Angular keeps this page when only it changes (another season
   * from the quick search or the side bar), so a new one loads that season in place of the one shown. */
  readonly seasonID = input.required({ transform: (value: unknown) => numberAttribute(value, 0) });
  /** The season shown: the route's, or the current season's ID once known. */
  readonly shownSeasonID = this.store.shownSeasonID;
  readonly seasonName = this.store.seasonName;
  /** What the season is and has: its header, champions, and which sections have nothing to show. */
  readonly summary = this.store.summary;
  /** When open voting closes, as the page shows it. */
  readonly votingCloses = computed(() => {
    const closes = this.summary()?.awardVotingClosesAt;
    return closes ? (pageDate(fromRequiredApiDate(closes)) ?? '') : '';
  });
  /** A backfilled or ended season without any matches: the schedule and this week say so. */
  readonly noMatches = computed(() => missing(this.summary(), s => s.matchCount));
  /** The same, and no playoff match with a time either: the calendar has nothing. */
  readonly noSchedule = computed(() => missing(this.summary(), s => s.matchCount + s.scheduledBracketMatchCount));
  readonly noBracket = computed(() => missing(this.summary(), s => s.bracketMatchCount));
  /** A tournament is a bracket only (no schedule or standings). */
  readonly isTournament = computed(() => this.summary()?.format === 'Tournament');
  /** The format's pill, for a season that is not a league season. */
  readonly formatLabel = computed(() => this.isTournament() ? seasonFormatLabel(this.summary()?.format) : null);
  /** Why sections a league season has are not there. */
  readonly formatNotice = computed(() => this.isTournament()
    ? 'A tournament: a bracket only, with no regular season schedule or standings.'
    : null);
  /** The name is in (or failed to load). */
  readonly nameLoaded = this.store.nameLoaded;
  /** The current and upcoming signups, drafts and seasons (empty until they load, or if they fail). */
  private readonly events = this.store.events;
  readonly eventsLoaded = this.store.eventsLoaded;
  /** The head is a skeleton until the name and whether to offer Sign up are known, so nothing moves. */
  readonly ready = computed(() => this.nameLoaded() && this.eventsLoaded());
  /** The server's time while the browser takes over its page, then the browser's (pageNow). */
  readonly now = pageNow();
  /** Sign up is offered only while this season's signups are open. */
  readonly canSignUp = computed(() => signupsOpen(this.events(), this.shownSeasonID(), this.now()));
  /** Ordered Signup / Draft / Regular season lifecycle steps when `/api/events` includes this season. */
  readonly phases = computed(() => seasonPhaseSteps(this.events(), this.shownSeasonID(), this.now()));
  /** Active season indicator for live seasons not imported from the archive. */
  readonly isCurrentSeason = computed(() => {
    const s = this.summary();
    return s != null && !s.hasEnded && !s.isHistorical;
  });
  /** Historical era description for archived seasons. */
  readonly eraLabel = computed(() => {
    const s = this.summary();
    return s?.isHistorical ? grifballEra(s.year, s.gameVersionSlug).label : null;
  });

  constructor() {
    this.store.seasonID.use(this.seasonID);
    describePage(() => {
      const summary = this.summary();
      return summary ? describeSeason(summary) : null;
    });
    afterRenderEffect(() => {
      const metric = this.rankByMetric();
      const section = this.seasonPlayersSection()?.nativeElement;
      if (!metric || !section) {
        this.scrolledForRankBy = null;
        return;
      }
      const key = `${this.shownSeasonID()}:${metric}`;
      if (this.scrolledForRankBy === key)
        return;
      this.scrolledForRankBy = key;
      this.scrollToAndFollow(section);
    });
    inject(DestroyRef).onDestroy(() => this.stopFollowing?.());
  }

  /**
   * Scrolls to the section, then again whenever the page's size changes (the sections above it fill in after the
   * first scroll and push it down), until the reader scrolls, presses a key or touches the page, or a few seconds pass.
   */
  private scrollToAndFollow(section: HTMLElement): void {
    this.stopFollowing?.();
    const reduced = typeof matchMedia === 'function' && matchMedia('(prefers-reduced-motion: reduce)').matches;
    section.scrollIntoView({ behavior: reduced ? 'auto' : 'smooth', block: 'start' });
    if (typeof ResizeObserver === 'undefined')
      return;

    // The observer reports once when it starts watching: that is not a change
    let started = false;
    const observer = new ResizeObserver(() => {
      if (started)
        section.scrollIntoView({ behavior: 'auto', block: 'start' });
      started = true;
    });
    // The page itself: it grows with its content (the body does not: the page scrolls inside the side nav's content)
    observer.observe(this.host);
    const readerActed = ['wheel', 'touchstart', 'keydown', 'pointerdown'];
    const stop = () => {
      observer.disconnect();
      clearTimeout(timer);
      readerActed.forEach(e => removeEventListener(e, stop));
      this.stopFollowing = null;
    };
    const timer = setTimeout(stop, FOLLOW_MS);
    readerActed.forEach(e => addEventListener(e, stop, { passive: true }));
    this.stopFollowing = stop;
  }

  ngOnInit(): void {
    this.store.loadEvents();
  }

  /** The bracket was made again or reseeded: the server cleared its champion, so the summary is read again. */
  getSummary(): void {
    this.store.loadSummary();
  }
}
