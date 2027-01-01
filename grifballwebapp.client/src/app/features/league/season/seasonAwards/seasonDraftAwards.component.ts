import { ChangeDetectionStrategy, Component, computed, effect, inject, input, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import type { StaffSeasonAwardDto } from '@api/models';
import { SeasonAwardsService } from '@api/services/season-awards.service';
import { AccountService } from '@core/auth/account.service';
import { liveReload } from '@core/live/liveReload';
import { LiveTopics } from '@core/live/liveTopics';
import { SeasonAwardsComponent } from './seasonAwards.component';

/**
 * The awards staff have prepared and not published (#885), for staff alone: the season's page shows them under the published
 * ones, with a link to the editor. Anyone else, and a season with none, shows nothing and asks the API for nothing.
 */
@Component({
  selector: 'app-season-draft-awards',
  imports: [RouterLink, SeasonAwardsComponent],
  template: `
    @if (drafts().length) {
      <app-season-awards [awards]="drafts()" [seasonID]="seasonID()" heading="Awards not published yet"
        note="Only commissioners and sysadmins see these until they are published." />
      <p class="hud-muted"><a class="hud-text-link" [routerLink]="['/seasonAwardsEdit', seasonID()]">Edit and publish the awards</a></p>
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SeasonDraftAwardsComponent {
  private readonly api = inject(SeasonAwardsService);
  private readonly account = inject(AccountService);

  readonly seasonID = input.required<number>();

  private readonly staffAwards = signal<StaffSeasonAwardDto[]>([]);
  /** The drafts, as the page lists awards. */
  readonly drafts = computed(() => this.staffAwards().filter(a => a.givenByStaff && !a.isPublished));
  private readonly isStaff = computed(() => this.account.isEventOrganizer() || this.account.isSysAdmin());

  constructor() {
    effect(() => this.load());
    liveReload(() => this.isStaff() ? [LiveTopics.staffAwards] : [], () => this.load());
  }

  private load(): void {
    const seasonID = this.seasonID();
    if (!this.isStaff() || !seasonID) {
      this.staffAwards.set([]);
      return;
    }
    this.api.getStaffSeasonAwards({ seasonID }).subscribe({
      next: awards => this.staffAwards.set(awards),
      error: () => this.staffAwards.set([]),
    });
  }
}
