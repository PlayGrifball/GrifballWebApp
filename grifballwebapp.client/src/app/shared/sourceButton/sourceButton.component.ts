import { ChangeDetectionStrategy, Component, computed, DestroyRef, inject, input } from '@angular/core';
import { MatDialog } from '@angular/material/dialog';
import type { SourcePage } from '@api/models';
import { SourceButtonStore, SourceQuery } from './sourceButton.store';

/**
 * A page's "Source" button: where what the page shows came from (the archive's sheets and cells). Shown only when
 * something is recorded for the page; the dialog is loaded when first opened.
 */
@Component({
  selector: 'app-source-button',
  template: `
    @if (total() > 0) {
      <button type="button" class="hud-btn source-btn" aria-haspopup="dialog" (click)="open()">Source</button>
    }
  `,
  styles: `
    :host { display: contents; }
    .source-btn { align-self: flex-start; }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [SourceButtonStore],
})
export class SourceButtonComponent {
  private readonly dialog = inject(MatDialog);
  private readonly store = inject(SourceButtonStore);

  /** Which kind of page this is. */
  readonly page = input.required<SourcePage>();
  /** The page's ID; nothing is asked while there is none (or it is 0). */
  readonly key = input.required<string | number | null | undefined>();

  private readonly query = computed<SourceQuery | null>(() => {
    const key = this.key();
    return key ? { page: this.page(), key: String(key) } : null;
  });

  readonly total = this.store.total;

  /** The dialog is on its way: further clicks open no second one. */
  private opening = false;
  private destroyed = false;

  constructor() {
    this.store.query.use(this.query);
    inject(DestroyRef).onDestroy(() => this.destroyed = true);
  }

  async open(): Promise<void> {
    const data = this.query();
    if (!data || this.opening) return;
    this.opening = true;
    try {
      const { SourceDialogComponent } = await import('./sourceDialog.component');
      // Not for a page left (or changed) meanwhile
      if (!this.destroyed && this.query() === data)
        this.dialog.open(SourceDialogComponent, { data, width: '720px', maxWidth: '95vw', maxHeight: '85vh' });
    } finally {
      this.opening = false;
    }
  }
}
