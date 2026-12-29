import { ChangeDetectionStrategy, Component, computed, inject, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { SITE_CARD_LABELS, SiteCardKind } from '../richText';
import { RichTextCardStore } from './richTextCard.store';

/** A season, team, player or season match of the site, as a card that links to its page. */
@Component({
  selector: 'app-rich-text-card',
  imports: [RouterLink],
  templateUrl: './richTextCard.component.html',
  styleUrl: './richTextCard.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [RichTextCardStore],
})
export class RichTextCardComponent {
  private readonly store = inject(RichTextCardStore);

  readonly kind = input.required<SiteCardKind>();
  readonly id = input.required<number>();

  readonly label = computed(() => SITE_CARD_LABELS[this.kind()]);
  /** Named by its number until its page has been read (or when it can't be). */
  readonly title = computed(() => this.store.info()?.title ?? `${this.label()} #${this.id()}`);
  readonly detail = computed(() => this.store.info()?.detail ?? null);
  readonly link = computed(() => this.store.info()?.link ?? this.fallbackLink());

  constructor() {
    this.store.kind.use(this.kind);
    this.store.id.use(this.id);
  }

  /** Where a card goes before its page is read: a team's franchise page needs no season. */
  private fallbackLink(): string[] {
    const id = String(this.id());
    switch (this.kind()) {
      case 'season': return ['/season', id];
      case 'team': return ['/history', 'team', id];
      case 'player': return ['/profile', id];
      case 'match': return ['/seasonmatch', id];
    }
  }
}
