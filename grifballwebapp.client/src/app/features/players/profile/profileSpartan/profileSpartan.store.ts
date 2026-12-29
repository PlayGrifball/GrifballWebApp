import { HttpErrorResponse } from '@angular/common/http';
import { DestroyRef, inject, Injectable, signal } from '@angular/core';
import { MatSnackBar } from '@angular/material/snack-bar';
import type { HaloItemDto, SpartanCatalog, SpartanChoice, SpartanProfileDto } from '@api/models';
import { MyProfileService } from '@api/services/my-profile.service';
import { backgroundRead } from '@core/http/backgroundRead';
import { problemText } from '@shared/errorText';

const pollEvery = 30_000;
/** A running render is looked at more often, for its progress. */
const pollRenderingEvery = 10_000;

/** The signed-in user's Spartan: what shows (their choice or their equipped set), the render service's catalog to choose from, and the render. One per panel. */
@Injectable()
export class ProfileSpartanStore {
  private readonly api = inject(MyProfileService);
  private readonly snackBar = inject(MatSnackBar);
  private pollTimer: ReturnType<typeof setTimeout> | undefined;

  constructor() {
    inject(DestroyRef).onDestroy(() => clearTimeout(this.pollTimer));
  }

  private readonly _profile = signal<SpartanProfileDto | null>(null);
  readonly profile = this._profile.asReadonly();
  private readonly _catalog = signal<SpartanCatalog | null>(null);
  readonly catalog = this._catalog.asReadonly();
  private readonly _items = signal<HaloItemDto[] | null>(null);
  /** Halo's names and pictures of what the catalog offers; null until loaded. */
  readonly items = this._items.asReadonly();
  private readonly _busy = signal(false);
  readonly busy = this._busy.asReadonly();

  /** `background`: the poll's own read, which raises no notice. */
  load(background = false): void {
    this.api.getMySpartan(undefined, background ? backgroundRead() : undefined).subscribe({
      next: profile => {
        this._profile.set(profile);
        this.pollWhileWaiting(profile);
      },
      error: (error: HttpErrorResponse) => this.snackBar.open(problemText(error, "Couldn't load your Spartan."), 'Close'),
    });
  }

  /** A render that is asked for or running finishes without the page doing anything: look again until it has. */
  private pollWhileWaiting(profile: SpartanProfileDto): void {
    clearTimeout(this.pollTimer);
    if (profile.renderState === 'Requested' || profile.renderState === 'Rendering')
      this.pollTimer = setTimeout(() => this.load(true), profile.renderState === 'Rendering' ? pollRenderingEvery : pollEvery);
  }

  loadCatalog(): void {
    if (this._catalog()) return;
    this.api.getSpartanCatalog().subscribe({
      next: catalog => this._catalog.set(catalog),
      error: (error: HttpErrorResponse) => this.snackBar.open(problemText(error, "The Spartan catalog isn't available right now."), 'Close'),
    });
  }

  /** Asked each time the editor opens until some are in: they are collected over hours the first time. */
  loadItems(): void {
    if (this._items()?.length) return;
    this.api.getSpartanItems().subscribe({
      next: items => this._items.set(items),
      error: (error: HttpErrorResponse) => this.snackBar.open(problemText(error, "Halo's names and pictures aren't available right now."), 'Close'),
    });
  }

  save(choice: SpartanChoice): void {
    this.run(this.api.setMySpartan({ body: choice }), 'Spartan saved. It renders in a few minutes.', "Couldn't save your Spartan.");
  }

  reset(): void {
    this.run(this.api.clearMySpartan(), 'Your equipped Spartan shows again.', "Couldn't reset your Spartan.");
  }

  render(): void {
    this.run(this.api.renderMySpartan(), 'Render asked for. It takes a few minutes.', "Couldn't ask for a render.");
  }

  private run(call: import('rxjs').Observable<unknown>, done: string, failed: string): void {
    this._busy.set(true);
    call.subscribe({
      next: () => {
        this._busy.set(false);
        this.snackBar.open(done, 'Close');
        this.load();
      },
      error: (error: HttpErrorResponse) => {
        this._busy.set(false);
        this.snackBar.open(problemText(error, failed), 'Close');
      },
    });
  }
}
