import { ChangeDetectionStrategy, Component, computed, inject, input, numberAttribute } from '@angular/core';
import { DatePipe } from '@angular/common';
import { MatButtonModule } from '@angular/material/button';
import { RouterLink } from '@angular/router';
import type { SeasonSummaryDto } from '@api/models';
import { DataNoticeComponent } from '@shared/dataNotice/dataNotice.component';
import { describePage, type PageDescription } from '@shared/pageMeta';
import { RichTextContentComponent } from '@shared/richText/richTextContent/richTextContent.component';
import { SkeletonComponent } from '@shared/skeleton/skeleton.component';
import { SeasonTabsComponent } from '../season/seasonTabs/seasonTabs.component';
import { SeasonRulesStore } from './seasonRules.store';

/** A season's rules page, for search engines and link previews. */
export function describeSeasonRules(summary: SeasonSummaryDto): PageDescription {
  const season = summary.division ? `${summary.seasonName} – ${summary.division}` : summary.seasonName;
  return {
    title: `${season} · Rules`,
    description: `The rules ${season} (${summary.leagueName}) is played under.`,
    path: `/season/${summary.seasonID}/rules`,
  };
}

/** A season's rules: the league's own text, drawn from its document. Staff also see a draft, and a link to write them. */
@Component({
  selector: 'app-season-rules',
  imports: [DataNoticeComponent, DatePipe, MatButtonModule, RouterLink, RichTextContentComponent, SeasonTabsComponent, SkeletonComponent],
  templateUrl: './seasonRules.component.html',
  styleUrl: './seasonRules.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [SeasonRulesStore],
})
export class SeasonRulesComponent {
  private readonly store = inject(SeasonRulesStore);

  /** The :seasonID of the route. Angular keeps this page when only it changes, so a new one shows that season's rules. */
  readonly seasonID = input.required({ transform: numberAttribute });

  readonly summary = this.store.summary;
  readonly rules = this.store.rules;
  readonly content = this.store.content;
  readonly firstLoad = this.store.firstLoad;
  readonly failed = this.store.failed;
  readonly noSuchSeason = this.store.noSuchSeason;
  readonly isStaff = this.store.isStaff;
  /** Rules only staff see: a draft. */
  readonly isDraft = computed(() => this.content() !== null && this.rules()?.isPublished === false);

  constructor() {
    this.store.seasonID.use(this.seasonID);
    describePage(() => {
      const summary = this.summary();
      return summary && this.rules()?.isPublished ? describeSeasonRules(summary) : null;
    });
  }
}
