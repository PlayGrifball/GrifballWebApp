import { HttpErrorResponse } from '@angular/common/http';
import { computed, DestroyRef, effect, inject, Injectable, signal } from '@angular/core';
import { rxResource, takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatSnackBar } from '@angular/material/snack-bar';
import type { MatchBlendDto } from '@api/models';
import { MatchBlendService } from '@api/services/match-blend.service';
import { backgroundRead } from '@core/http/backgroundRead';
import { AppLog } from '@core/telemetry/appLog';
import { problemText } from '@shared/errorText';
import { StoreInput } from '@shared/storeInput';
import { resourceView } from '@shared/resourceView';

/** How often the file's making is looked in on (ms). */
export const BLEND_POLL_MS = 5000;

/** A match's Blender file: where it is, followed while it is made, and asking for one. One per match page (the component provides it). */
@Injectable()
export class MatchBlendStore {
  private readonly api = inject(MatchBlendService);
  private readonly log = inject(AppLog);
  private readonly snackBar = inject(MatSnackBar);
  private readonly destroyed = inject(DestroyRef);
  private timer: ReturnType<typeof setTimeout> | undefined;

  /** The match: the component's input. */
  readonly matchID = new StoreInput<string>();

  private readonly loaded = resourceView(rxResource({
    params: () => this.matchID.value(),
    stream: ({ params }) => this.api.getMatchBlend({ matchID: params }),
  }), null);
  /** Where the file is, by the last look at it since the page asked; null until one was. */
  private readonly followed = signal<{ matchID: string, status: MatchBlendDto } | null>(null);

  /** Where the match's file is; null until the server has said. */
  readonly status = computed<MatchBlendDto | null>(() => {
    const followed = this.followed();
    return followed && followed.matchID === this.matchID.value() ? followed.status : this.loaded.value();
  });
  readonly failed = this.loaded.failed;
  private readonly asking = signal(false);
  /** Asked for, waiting its turn, or being made. */
  readonly making = computed(() => this.asking() || (this.status()?.state ?? 'Idle') !== 'Idle');

  constructor() {
    this.destroyed.onDestroy(() => clearTimeout(this.timer));
    // Also a file that was being made before the page came
    effect(() => this.follow());
  }

  /** Looks again shortly, while the file is being made. */
  private follow(): void {
    clearTimeout(this.timer);
    const matchID = this.matchID.value();
    if (matchID && (this.status()?.state ?? 'Idle') !== 'Idle')
      this.timer = setTimeout(() => this.look(matchID), BLEND_POLL_MS);
  }

  /** Has the file made (again, when there is one). */
  make(): void {
    const matchID = this.matchID.value();
    if (!matchID || this.making())
      return;
    this.asking.set(true);
    this.api.makeMatchBlend({ matchID }).subscribe({
      next: status => {
        this.asking.set(false);
        this.followed.set({ matchID, status });
      },
      error: error => {
        this.asking.set(false);
        this.log.error("Failed to ask for a match's Blender file", error);
        this.snackBar.open(problemText(error, "Couldn't ask for the Blender file."), 'Close');
      },
    });
  }

  private look(matchID: string): void {
    this.api.getMatchBlend({ matchID }, backgroundRead()).pipe(takeUntilDestroyed(this.destroyed)).subscribe({
      next: status => this.followed.set({ matchID, status }),
      // One look without an answer is no end: it is looked at again, unless the server said no (signed out, no longer staff)
      error: (error: HttpErrorResponse) => {
        if (error.status === 0 || error.status >= 500)
          this.follow();
      },
    });
  }
}
