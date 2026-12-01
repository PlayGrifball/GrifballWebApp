import { DestroyRef, inject, Injectable, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import type { PageSourceDto } from '@api/models';
import { PageSourcesService } from '@api/services/page-sources.service';
import type { SourceQuery } from './sourceButton.store';

/** How many rows are asked for at a time. */
export const SourcePageSize = 100;

/** A page's sources as the dialog shows them: loaded a page at a time, each added to the ones before. */
@Injectable()
export class SourceDialogStore {
  private readonly api = inject(PageSourcesService);
  private readonly destroyRef = inject(DestroyRef);

  private readonly loadedRows = signal<PageSourceDto[]>([]);
  private readonly count = signal(0);
  private readonly busy = signal(false);
  private readonly error = signal(false);

  readonly rows = this.loadedRows.asReadonly();
  readonly total = this.count.asReadonly();
  readonly loading = this.busy.asReadonly();
  readonly failed = this.error.asReadonly();

  /** Loads the next rows of the page (the first, or after a failure the same ones again); nothing while some are coming. */
  loadMore(query: SourceQuery): void {
    if (this.busy()) return;
    this.busy.set(true);
    this.error.set(false);
    this.api.getPageSources({ page: query.page, key: query.key, skip: this.loadedRows().length, take: SourcePageSize })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: sources => {
          this.loadedRows.update(rows => [...rows, ...sources.rows]);
          this.count.set(sources.total);
          this.busy.set(false);
        },
        error: () => {
          this.error.set(true);
          this.busy.set(false);
        },
      });
  }
}
