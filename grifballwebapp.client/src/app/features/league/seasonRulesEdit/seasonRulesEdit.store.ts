import { HttpErrorResponse } from '@angular/common/http';
import { computed, effect, inject, Injectable, signal, untracked } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import type { SeasonDto, SeasonRulesDto } from '@api/models';
import { BlogService } from '@api/services/blog.service';
import { EventOrganizerService } from '@api/services/event-organizer.service';
import { SeasonRulesService } from '@api/services/season-rules.service';
import { nullWhenNotFound } from '@core/http/nullWhenNotFound';
import { liveReload } from '@core/live/liveReload';
import { LiveTopics } from '@core/live/liveTopics';
import { AppLog } from '@core/telemetry/appLog';
import { errorText } from '@shared/errorText';
import { resourceView } from '@shared/resourceView';
import { StoreInput } from '@shared/storeInput';
import { catchError, finalize, map, Observable, of, switchMap, tap } from 'rxjs';

/** A season's rules being written: loading them, saving, publishing and copying them from another season. One per page (the component provides it). */
@Injectable()
export class SeasonRulesEditStore {
  private readonly api = inject(SeasonRulesService);
  private readonly blog = inject(BlogService);
  private readonly organizer = inject(EventOrganizerService);
  private readonly log = inject(AppLog);

  /** The route's season: the component's input. */
  readonly seasonID = new StoreInput<number>();

  private readonly loaded = resourceView(rxResource({
    params: () => this.seasonID.value(),
    stream: ({ params }) => this.api.getSeasonRules({ seasonID: params }).pipe(nullWhenNotFound()),
  }), null);

  /** The season, for its name; null when there is no such season. */
  private readonly season = resourceView(rxResource({
    params: () => this.seasonID.value(),
    stream: ({ params }) => this.organizer.getSeason({ seasonID: params }).pipe(nullWhenNotFound()),
  }), null as SeasonDto | null);

  /** The other seasons, for "start from another season's rules" (empty if they fail to load). */
  private readonly seasons = resourceView(rxResource({
    params: () => this.seasonID.value(),
    stream: () => this.organizer.getSeasons().pipe(catchError(error => {
      this.log.error('Failed to load the seasons to copy rules from', error);
      return of([] as SeasonDto[]);
    })),
  }), [] as SeasonDto[]);

  /** The last rules read for a season: what stays on the page while a later read fails. */
  private readonly lastRead = signal<SeasonRulesDto | null>(null);

  /** The rules as the server has them now (staff see a draft too); no content: none written yet. A read that fails keeps the last ones. */
  readonly rules = computed(() => {
    if (this.loaded.hasValue() && !this.unreadable())
      return this.loaded.value();
    return this.lastReadHere();
  });
  /** The last rules read, when they are of this season. */
  private readonly lastReadHere = computed(() => {
    const last = this.lastRead();
    return last !== null && last.seasonID === this.seasonID.value() ? last : null;
  });
  readonly seasonName = computed(() => this.season.value()?.seasonName ?? null);
  readonly firstLoad = this.loaded.firstLoad;
  /** The rules could not be read at all. A later read that fails is not this: the page, and the text typed in it, stay. */
  readonly failed = computed(() => this.loaded.failing() && this.held()?.seasonID !== this.seasonID.value());
  readonly otherSeasons = computed(() => this.seasons.value().filter(s => s.seasonID !== this.seasonID.value()));
  /** There is no such season. */
  readonly missing = computed(() => this.loaded.resolved() && this.loaded.value() === null && this.lastReadHere() === null);

  /**
   * Rules were held for this season and a later read finds none (not found) or only a visitor's empty draft (no version): the
   * writer was signed out, or can't read them now. Not a change by someone else; the text typed stays, and the page says so.
   */
  readonly unreadable = computed(() => {
    const held = this.held();
    if (held === null || held.version === null || held.seasonID !== this.seasonID.value() || !this.loaded.resolved())
      return false;
    return (this.loaded.value()?.version ?? null) === null;
  });

  /**
   * The version the text being written is based on: what was read when the page opened, then what each of its own saves
   * answered. Saves are made against it, so someone else's change in between is refused (409) rather than overwritten.
   */
  private readonly held = signal<{ seasonID: number, version: string | null } | null>(null);
  /** Someone else changed the rules since the text was read: it is kept, and the writer chooses what comes of it. */
  readonly changedUnderIt = computed(() => {
    const held = this.held();
    return held !== null && held.seasonID === this.seasonID.value() && this.loaded.resolved() && !this.unreadable() && (this.loaded.value()?.version ?? null) !== held.version;
  });

  private readonly _busy = signal(false);
  /** A change is on its way. */
  readonly busy = this._busy.asReadonly();
  private readonly _error = signal('');
  /** Why the last change failed. */
  readonly error = this._error.asReadonly();

  constructor() {
    // The page's text is based on the rules as the first read of a season has them
    effect(() => {
      const seasonID = this.seasonID.value();
      if (seasonID !== undefined && this.loaded.resolved() && untracked(() => this.held()?.seasonID !== seasonID))
        untracked(() => this.held.set({ seasonID, version: this.loaded.value()?.version ?? null }));
    });
    effect(() => {
      if (this.loaded.hasValue() && this.loaded.value() !== null && !this.unreadable())
        this.lastRead.set(this.loaded.value());
    });
    // Others' changes come to the page by themselves
    liveReload(() => { const seasonID = this.seasonID.value(); return seasonID ? [LiveTopics.season(seasonID)] : []; }, () => this.loaded.reload());
  }

  /** Takes the rules as they are now as what the text is based on: the next save overwrites theirs. */
  adopt(): void {
    this.held.set({ seasonID: this.seasonID.value()!, version: this.loaded.value()?.version ?? null });
  }

  /** Saves the text (a new draft, or over the rules there); `saved` runs once it is. */
  save(content: string, saved: () => void): void {
    this.change(this.api.writeSeasonRules({ seasonID: this.seasonID.value()!, body: { content, version: this.version() } }), 'Failed to save the rules', saved);
  }

  /** Saves the text, then publishes it: `done` runs once both are. */
  saveAndPublish(content: string, saved: () => void, done: () => void): void {
    const seasonID = this.seasonID.value()!;
    // One chain in one change: busy stays on from the save to the answer of the publish, so no button comes back in between
    const chain = this.api.writeSeasonRules({ seasonID, body: { content, version: this.version() } }).pipe(
      tap(rules => {
        this.take(rules);
        saved();
      }),
      switchMap(() => this.api.publishSeasonRules({ seasonID, body: { version: this.version() } })),
    );
    this.change(chain, 'Failed to save and publish the rules', done);
  }

  publish(done: () => void): void {
    this.change(this.api.publishSeasonRules({ seasonID: this.seasonID.value()!, body: { version: this.version() } }), 'Failed to publish the rules', done);
  }

  unpublish(): void {
    this.change(this.api.unpublishSeasonRules({ seasonID: this.seasonID.value()!, body: { version: this.version() } }), 'Failed to take the rules back to a draft', () => undefined);
  }

  /** Takes another season's rules as this season's draft, in place of any it has; `done` runs once it is. */
  copyFrom(fromSeasonID: number, done: () => void): void {
    this.change(this.api.copySeasonRules({ seasonID: this.seasonID.value()!, body: { fromSeasonID, version: this.version() } }), 'Failed to copy the rules', done);
  }

  /** Uploads an image and answers where it is read from (the blog's uploads). */
  readonly uploadImage = (image: File): Observable<string> =>
    this.blog.uploadBlogImage({ body: { image } }).pipe(map(uploaded => uploaded.url));

  private version(): string | null {
    return this.held()?.version ?? null;
  }

  /** What a save, publish or copy answered is the rules now, and what the next save is made against. */
  private take(rules: SeasonRulesDto): void {
    this.loaded.set(rules);
    this.held.set({ seasonID: rules.seasonID, version: rules.version });
  }

  private change(call: Observable<SeasonRulesDto>, failure: string, done: () => void): void {
    this._busy.set(true);
    this._error.set('');
    call.pipe(finalize(() => this._busy.set(false))).subscribe({
      next: rules => {
        this.take(rules);
        done();
      },
      error: (error: HttpErrorResponse) => {
        this._error.set(errorText(error, failure));
        this.log.error(failure, error);
        // Someone else's change: read it, so the page says so and the text typed stays
        if (error.status === 409)
          this.loaded.reload();
      },
    });
  }
}
