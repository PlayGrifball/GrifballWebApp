import { ChangeDetectionStrategy, Component, computed, DestroyRef, inject, input } from '@angular/core';
import { MatDialog } from '@angular/material/dialog';
import type { SourcePage } from '@api/models';
import { SourceButtonStore, SourceQuery } from './sourceButton.store';

/**
 * A page's "View sources" link: where what the page shows came from (the archive's sheets and cells). Shown only when
 * something is recorded for the page; the dialog is loaded when first opened.
 */
@Component({
  selector: 'app-source-button',
  template: `
    @if (total() > 0) {
      @if (dot()) {
        <span aria-hidden="true">·</span>
      }
      <button type="button" class="source-link" aria-haspopup="dialog" (click)="open()">View sources</button>
    }
  `,
  styles: `
    :host { display: contents; }
    .source-link {
      display: inline-flex;
      align-items: center;
      min-height: 44px;
      padding: 0 8px;
      border: 0;
      background: none;
      color: var(--hud-accent);
      font: 13px var(--hud-font-mono);
      letter-spacing: 0.04em;
      text-decoration: underline;
      text-underline-offset: 3px;
      cursor: pointer;
    }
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
  /** A dot before the link, where it follows other items of a line. Shown only with the link. */
  readonly dot = input(false);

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
        this.dialog.open(SourceDialogComponent, { data, width: '720px', maxWidth: '95vw', maxHeight: '85vh', panelClass: 'source-dialog' });
    } finally {
      this.opening = false;
    }
  }
}
