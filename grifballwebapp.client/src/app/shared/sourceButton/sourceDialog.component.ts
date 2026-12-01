import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { MatDialogModule, MAT_DIALOG_DATA } from '@angular/material/dialog';
import type { PageSourceDto } from '@api/models';
import type { SourceQuery } from './sourceButton.store';
import { SourceDialogStore } from './sourceDialog.store';

/** A row's entity in words; one not listed shows as its type's name. */
const EntityLabels: Record<string, string> = {
  User: 'Player',
  Season: 'Season',
  MatchmakingSeason: 'Late League season',
  Team: 'Team',
  TeamPlayer: 'Roster spot',
  PlayerSeasonStat: 'Season stats',
  MatchmakingPlayerStat: 'Late League stats',
  MatchmakingLadderRank: 'Ladder rank',
  PlayerChampionship: 'Championship',
  SeasonAward: 'Award',
  SeasonMatch: 'Scheduled match',
  RecordedGame: 'Recorded game',
  RecordedGameTeam: 'Recorded game side',
  RecordedGameParticipant: 'Recorded game player',
  MatchedMatch: 'Late League match',
  Match: 'Halo Infinite match',
};

/** The rows of one source (a workbook or page). */
export interface SourceGroup {
  sourceID: string;
  title: string;
  url: string | null;
  rows: PageSourceDto[];
}

/** The rows in their order, split where the source changes: rows loaded later are only ever added at the end. */
export function bySource(rows: readonly PageSourceDto[]): SourceGroup[] {
  const groups: SourceGroup[] = [];
  for (const row of rows) {
    let group = groups.at(-1);
    if (group?.sourceID !== row.sourceID) {
      group = { sourceID: row.sourceID, title: row.sourceTitle ?? row.sourceID, url: row.sourceUrl, rows: [] };
      groups.push(group);
    }
    group.rows.push(row);
  }
  return groups;
}

/** Where what a page shows came from: each source with the tabs, cells and text read from it. */
@Component({
  selector: 'app-source-dialog',
  imports: [MatDialogModule],
  templateUrl: './sourceDialog.component.html',
  styleUrl: './sourceDialog.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [SourceDialogStore],
})
export class SourceDialogComponent {
  private readonly query = inject<SourceQuery>(MAT_DIALOG_DATA);
  private readonly store = inject(SourceDialogStore);

  readonly rows = this.store.rows;
  readonly total = this.store.total;
  readonly loading = this.store.loading;
  readonly failed = this.store.failed;
  readonly groups = computed(() => bySource(this.rows()));

  constructor() {
    this.loadMore();
  }

  loadMore(): void {
    this.store.loadMore(this.query);
  }

  label(row: PageSourceDto): string {
    return EntityLabels[row.entity] ?? row.entity;
  }

  /** A row's tab and cells, when the import knows them. */
  where(row: PageSourceDto): string {
    return [row.sheet, row.cells].filter(Boolean).join(' · ');
  }
}
