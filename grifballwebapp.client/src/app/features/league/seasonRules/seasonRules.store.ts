import { computed, inject, Injectable } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import type { SeasonSummaryDto } from '@api/models';
import { SeasonRulesService } from '@api/services/season-rules.service';
import { AccountService } from '@core/auth/account.service';
import { nullWhenNotFound } from '@core/http/nullWhenNotFound';
import { liveReload } from '@core/live/liveReload';
import { LiveTopics } from '@core/live/liveTopics';
import { resourceView } from '@shared/resourceView';
import { StoreInput } from '@shared/storeInput';
import { catchError, of } from 'rxjs';
import { SeasonSummaryService } from '../season/seasonSummary';

/** A season's rules and its summary (for the tabs). One per page (the component provides it). */
@Injectable()
export class SeasonRulesStore {
  private readonly api = inject(SeasonRulesService);
  private readonly summaries = inject(SeasonSummaryService);
  private readonly account = inject(AccountService);

  /** The route's season: the component's input. */
  readonly seasonID = new StoreInput<number>();

  /** Who is signed in decides whether a draft comes too: another account reads them again. null: there is no such season. */
  private readonly loaded = resourceView(rxResource({
    params: () => {
      const seasonID = this.seasonID.value();
      return seasonID === undefined ? undefined : { seasonID, viewer: this.account.personID() };
    },
    stream: ({ params }) => this.api.getSeasonRules({ seasonID: params.seasonID }).pipe(nullWhenNotFound()),
  }), null);

  // The summary is for the tabs and the page's name: without it the rules are still shown
  private readonly summaryLoaded = resourceView(rxResource({
    params: () => this.seasonID.value(),
    stream: ({ params }) => this.summaries.get(params).pipe(catchError(() => of(null))),
  }), null as SeasonSummaryDto | null);

  readonly rules = this.loaded.value;
  readonly summary = this.summaryLoaded.value;
  readonly firstLoad = this.loaded.firstLoad;
  readonly failed = this.loaded.failing;
  /** There is no such season (or it is not for this viewer to see). */
  readonly noSuchSeason = computed(() => this.loaded.resolved() && this.loaded.value() === null);
  /** The rules' text; null when the viewer sees none (none written, or not published and the viewer isn't staff). */
  readonly content = computed(() => this.rules()?.content ?? null);
  /** Staff are shown a draft, and can write the rules. */
  readonly isStaff = this.account.isEventOrganizer;

  constructor() {
    // Rules published, taken back or edited, or the season changed: read them again, in place
    liveReload(() => { const seasonID = this.seasonID.value(); return seasonID ? [LiveTopics.season(seasonID)] : []; }, () => {
      this.loaded.reload();
      this.summaryLoaded.reload();
    });
  }
}
