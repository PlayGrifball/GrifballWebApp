import { computed, inject, Injectable, signal } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import type { GameVersionOptionDto, LeagueOptionDto } from '@api/models';
import { EventOrganizerService } from '@api/services/event-organizer.service';
import { SeasonRulesService } from '@api/services/season-rules.service';
import { StoreInput } from '@shared/storeInput';
import { resourceView } from '@shared/resourceView';
import { catchError, of, tap } from 'rxjs';
import type { SeasonSettings } from '../api/seasonSettings';
import { SeasonSettingsApiService } from '../api/seasonSettingsApi.service';
import { AppLog } from '@core/telemetry/appLog';
import { errorText } from '@shared/errorText';
import type { HttpErrorResponse } from '@angular/common/http';

/**
 * The season editor's data: the season being edited (none for a new one), the games, leagues and seasons its selects
 * offer, and saving it. One per page (the component provides it).
 */
@Injectable()
export class SeasonEditStore {
  private readonly log = inject(AppLog);
  private readonly eventOrganizer = inject(EventOrganizerService);
  private readonly api = inject(SeasonSettingsApiService);
  private readonly rules = inject(SeasonRulesService);

  /** The route's season (0: a new one): the component's input. */
  readonly seasonID = new StoreInput<number>();

  /** The season to edit, loaded again for each season of the route (none for a new one): another drops the request still on its way. */
  private readonly loaded = resourceView(rxResource({
    params: () => {
      const seasonID = this.seasonID.value();
      return seasonID && seasonID > 0 ? seasonID : undefined;
    },
    stream: ({ params: seasonID }) => this.api.getSeason(seasonID).pipe(tap({ error: e => this.log.error('Failed to load the season', e) })),
  }), null);
  /** The season as it was loaded; null for a new one, while it loads, when there is no such season, or when it failed. */
  readonly season = this.loaded.value;
  /** The season to edit is on its way: the form is a skeleton. */
  readonly firstLoad = this.loaded.firstLoad;
  /** The season could not be loaded: the page says so, rather than offering a new season's form in its place. */
  readonly failed = this.loaded.failed;

  /** The season "Copy from" has chosen (null: none): its rules are looked for, to say whether there are any to copy. */
  readonly copyFromSeasonID = new StoreInput<number | null>();

  private readonly sourceRules = resourceView(rxResource({
    params: () => this.copyFromSeasonID.value() || undefined,
    stream: ({ params }) => this.rules.getSeasonRules({ seasonID: params }).pipe(catchError(() => of(null))),
  }), null);
  /** The season the form is of now (a new season has its ID once saved, while the route still says 0): its own rules are looked for. */
  readonly formSeasonID = new StoreInput<number>();

  private readonly ownRules = resourceView(rxResource({
    params: () => {
      const seasonID = this.formSeasonID.value();
      return seasonID && seasonID > 0 ? seasonID : undefined;
    },
    stream: ({ params }) => this.rules.getSeasonRules({ seasonID: params }).pipe(catchError(() => of(null))),
  }), null);
  /** The season copied from has rules to copy: without, "Copy Rules" is off. */
  readonly sourceHasRules = computed(() => !!this.sourceRules.value()?.content);
  /** This season has rules of its own, which a copy would replace. */
  readonly ownHasRules = computed(() => !!this.ownRules.value()?.content);

  /** The games and leagues a season can have (empty if they fail to load). */
  private readonly _gameVersions = signal<GameVersionOptionDto[]>([]);
  readonly gameVersions = this._gameVersions.asReadonly();
  private readonly _leagues = signal<LeagueOptionDto[]>([]);
  readonly leagues = this._leagues.asReadonly();
  /** Every season, for "Copy from" (empty if it fails to load). */
  private readonly _seasons = signal<SeasonSettings[]>([]);
  readonly seasons = this._seasons.asReadonly();

  /** Loads what the selects offer. Without them their selects are empty; the rest of the form still works. */
  loadOptions(): void {
    this.eventOrganizer.getGameVersions().subscribe({
      next: gameVersions => this._gameVersions.set(gameVersions),
      error: error => this.log.error('Failed to load the game versions', error),
    });
    this.eventOrganizer.getLeagues().subscribe({
      next: leagues => this._leagues.set(leagues),
      error: error => this.log.error('Failed to load the leagues', error),
    });
    this.api.getSeasons().subscribe({
      next: seasons => this._seasons.set(seasons),
      error: error => this.log.error('Failed to load the seasons to copy from', error),
    });
  }

  private readonly _saveError = signal('');
  /** Why the last save was refused, in the server's words; empty until one is. */
  readonly saveError = this._saveError.asReadonly();

  /** Saves the season; `saved` gets its ID (a new one's, once made). A failure is logged, and the page says why. */
  save(season: SeasonSettings, saved: (seasonID: number) => void): void {
    this._saveError.set('');
    this.api.upsertSeason(season).subscribe({
      next: seasonID => {
        saved(seasonID);
        // What the save changed (a copy of rules made): the next save is asked about what is there now
        this.ownRules.reload();
      },
      error: (result: HttpErrorResponse) => {
        this.log.error('Failed to save the season', result);
        this._saveError.set(errorText(result, 'The season could not be saved.'));
        // Rules written meanwhile are why a copy is refused: read again, the form asks to replace them
        this.ownRules.reload();
      },
    });
  }
}
