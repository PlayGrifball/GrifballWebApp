import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import type { SeasonAwardDto } from '@api/models';

/** The season's awards (its MVP, named awards, records): each award with its winners, a player linked to their profile and a team to its page. */
@Component({
  selector: 'app-season-awards',
  imports: [RouterLink],
  template: `
    <section class="awards hud-panel hud-panel--chamfer" [attr.aria-labelledby]="headingID()">
      <h2 [id]="headingID()" class="hud-h2 awards__title">{{heading()}}</h2>
      @if (note(); as text) {
        <p class="hud-muted">{{text}}</p>
      }
      <dl class="awards__grid">
        @for (award of awards(); track award.name) {
          <div class="award">
            <dt class="award__name">{{award.name}}</dt>
            @for (winner of award.winners; track $index) {
              <dd class="award__winner">
                @if (winner.userID != null) {
                  <a [routerLink]="['/profile', winner.userID]">{{winner.name}}</a>
                } @else if (winner.teamID != null) {
                  <a [routerLink]="['/season', seasonID(), 'team', winner.teamID]">{{winner.name}}</a>
                } @else {
                  {{winner.name}}
                }
                @if (winner.userID != null && winner.teamID != null) {
                  <a class="award__team" [routerLink]="['/season', seasonID(), 'team', winner.teamID]">{{winner.teamName}}</a>
                }
                @if (winner.value) {
                  <span class="award__value">{{winner.value}}</span>
                }
              </dd>
            }
          </div>
        }
      </dl>
    </section>
  `,
  styleUrl: './seasonAwards.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SeasonAwardsComponent {
  readonly awards = input.required<SeasonAwardDto[]>();
  readonly seasonID = input.required<number>();
  /** The section's title; the awards staff have not published have one of their own. */
  readonly heading = input('Awards');
  /** A line under the title, when the awards need one. */
  readonly note = input<string | null>(null);
  /** The title's ID, so the two lists on a page each label their own section. */
  readonly headingID = computed(() => this.heading() === 'Awards' ? 'season-awards' : 'season-awards-drafts');
}
