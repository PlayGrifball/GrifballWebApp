import { Component, OnInit, ChangeDetectionStrategy, computed, inject, input, linkedSignal, numberAttribute, viewChild } from '@angular/core';
import { RouterModule } from '@angular/router';
import { SeasonSettings } from '../api/seasonSettings';
import { seasonFormats } from '@shared/seasonFormats';
import { FormsModule, NgForm } from '@angular/forms';
import { MatInputModule } from '@angular/material/input';
import { MAT_FORM_FIELD_DEFAULT_OPTIONS, type MatFormFieldDefaultOptions, MatFormFieldModule } from '@angular/material/form-field';
import { MatButtonModule } from '@angular/material/button';
import { ErrorMessageComponent } from '@shared/validation/errorMessage.component';
import { MtxDatetimepickerModule, } from '@ng-matero/extensions/datetimepicker';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MatSelectModule } from '@angular/material/select';
import { provideDatePickers } from '@shared/datePickers';
import { SkeletonComponent } from '@shared/skeleton/skeleton.component';
import { DraftSettingsComponent } from './draftSettings/draftSettings.component';
import { SeasonEditStore } from './seasonEdit.store';

/** A new season: in the main league, its game still to choose. */
const newSeason = (): SeasonSettings => ({ leagueID: 1, gameVersionID: null, division: null, format: 'LeagueSeason', copyFromSeasonID: null } as SeasonSettings);

@Component({
    selector: 'app-season-edit',
    imports: [
        FormsModule,
        MatInputModule,
        MatFormFieldModule,
        MatButtonModule,
        ErrorMessageComponent,
        MtxDatetimepickerModule,
        RouterModule,
        MatCheckboxModule,
        MatSelectModule,
        SkeletonComponent,
        DraftSettingsComponent,
    ],
    templateUrl: './seasonEdit.component.html',
    styleUrl: './seasonEdit.component.scss',
    providers: [
        provideDatePickers(),
        SeasonEditStore,
        // A hint of two lines or more makes its field taller, the draft's section's too
        { provide: MAT_FORM_FIELD_DEFAULT_OPTIONS, useValue: { subscriptSizing: 'dynamic' } satisfies MatFormFieldDefaultOptions },
    ],
    changeDetection: ChangeDetectionStrategy.OnPush
})
export class SeasonEditComponent implements OnInit {
  private readonly store = inject(SeasonEditStore);

  readonly seasonForm = viewChild.required<NgForm>('seasonForm');
  /** The draft's section, which saves its own once the season is saved (a new one has no ID before). */
  private readonly draftSettings = viewChild(DraftSettingsComponent);

  /** The :seasonID of the route (0: a new season). Angular keeps this page when only it changes, so a new one resets
   * the form to that season. */
  readonly seasonID = input.required({ transform: (value: unknown) => numberAttribute(value, 0) });

  /** The form: the season once it arrives, a new one before (and for 0); empty again for each season of the route. */
  readonly model = linkedSignal<{ seasonID: number, season: SeasonSettings | null }, SeasonSettings>({
    source: () => ({ seasonID: this.seasonID(), season: this.store.season() }),
    computation: ({ season }) => season ?? newSeason(),
  });

  /** The formats a season can have. */
  readonly formats = seasonFormats;

  /** The games and leagues a season can have (empty if they fail to load). */
  readonly gameVersions = this.store.gameVersions;
  readonly leagues = this.store.leagues;

  /** Every season, for "Copy from" (chosen by its ID). */
  private readonly seasons = this.store.seasons;
  /** The season to edit is on its way: the form is a skeleton. */
  readonly firstLoad = this.store.firstLoad;
  /** It could not be loaded: an error in place of the form, never a new season's form that would save a copy. */
  readonly failed = this.store.failed;
  /** The seasons this one can copy from: all but itself. */
  readonly copyableSeasons = computed(() => this.seasons().filter(season => season.seasonID !== this.model().seasonID));
  /**
   * "Copy from"'s options: each season by its name. A name is only unique within its league, so a name that more than
   * one season has also says which league each one is in.
   */
  readonly copyOptions = computed(() => {
    const seasons = this.copyableSeasons();
    const leagueNames = new Map(this.leagues().map(league => [league.leagueID, league.name]));
    const counts = new Map<string, number>();
    for (const season of seasons)
      counts.set(season.seasonName, (counts.get(season.seasonName) ?? 0) + 1);
    return seasons.map(season => ({
      seasonID: season.seasonID,
      label: (counts.get(season.seasonName) ?? 0) > 1
        ? `${season.seasonName} (${leagueNames.get(season.leagueID) ?? 'League ' + season.leagueID})`
        : season.seasonName,
    }));
  });

  /** The season copied from has rules (staff read a draft too): without them "Copy Rules" can't be ticked. */
  readonly sourceHasRules = this.store.sourceHasRules;
  /** Why the last save was refused. */
  readonly saveError = this.store.saveError;
  /** This season has rules of its own: copying would replace them, which the editor must say it wants. */
  readonly ownHasRules = this.store.ownHasRules;
  /** Rules would be replaced and the editor has not said to. */
  readonly replaceUnconfirmed = computed(() => this.model().copyRules && this.ownHasRules() && this.sourceHasRules() && !this.model().replaceRules);

  /** Form edits replace the model rather than mutating it; another season to copy from starts the rules' copy over. */
  patch(changes: Partial<SeasonSettings>): void {
    this.model.update(model => ({ ...model, ...changes, ...('copyFromSeasonID' in changes ? { copyRules: false, replaceRules: false } : {}) }));
  }

  constructor() {
    this.store.seasonID.use(this.seasonID);
    this.store.copyFromSeasonID.use(computed(() => this.model().copyFromSeasonID));
    this.store.formSeasonID.use(computed(() => this.model().seasonID));
  }

  ngOnInit(): void {
    this.store.loadOptions();
  }

  onSubmit() {
    if (!this.seasonForm().valid) {
      return;
    }

    if (this.replaceUnconfirmed())
      return;
    // Rules the source hasn't are not copied (the box is off for such a season), and rules are never replaced unasked
    const model = this.model();
    const copying = model.copyRules && this.sourceHasRules();
    const settings = copying === model.copyRules && (copying || !model.replaceRules) ? model : { ...model, copyRules: copying, replaceRules: copying && model.replaceRules };
    // The rules are copied by this save and no other: the form doesn't ask for it again (the season's own rules are read again)
    this.store.save(settings, seasonID => {
      this.patch({ seasonID, copyRules: false, replaceRules: false });
      this.draftSettings()?.save(seasonID);
    });
  }
}
