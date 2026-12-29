import { HttpErrorResponse } from '@angular/common/http';
import { computed, inject, Injectable } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { MatchDetailsService } from '@api/services/match-details.service';
import { MyProfileService } from '@api/services/my-profile.service';
import { SpartanAnimationsService } from '@api/services/spartan-animations.service';
import { resourceView } from '@shared/resourceView';
import { StoreInput } from '@shared/storeInput';
import { catchError, firstValueFrom, forkJoin, from, map, of, switchMap } from 'rxjs';
import { WeaponClass } from './replayAnimation';
import { ClipsFile } from './replayScene';
import { readReplay, ReplayFile } from './replayFile';
import { onPhone } from '../../players';

/** Which replay to load: the match's, as decoded at `version` (the match's `replay.decodedAt`, which names the file). */
export interface MatchReplayRequest {
  matchID: string,
  version: string,
}

/** A player of the match who has an account on the site: their Xbox user ID (as the replay names its players) and their user. */
export interface ReplayUser {
  xuid: string,
  userID: number,
}

/**
 * A player's rendered Spartan: the address of its 3D model, of the small copy to show until that is here (null when there is
 * none, or it is the model itself), and of their first-person arms when the render has them.
 */
export interface ReplaySpartan {
  xuid: string,
  url: string,
  first: string | null,
  arms: string | null,
}

/**
 * The address of a Spartan's model for the theater: its light version when the render has one (several stand on the
 * court at once), and on a phone that version's phone copy (its pictures already as small as a phone keeps them: eight
 * Spartans' large pictures decoded at once were more than a phone's tab has), else the full model; null when it has no
 * model. The render's time is in the address, so a new render is not shown from the cache of an old one.
 */
export const theaterModelUrl = (userID: number, files: readonly string[], renderedAt: string | null, phone = onPhone()): string | null => {
  const name = [...(phone ? ['glb-phone'] : []), 'glb-lite', 'glb'].find(model => files.includes(model));
  if (!name) return null;
  const version = renderedAt ? '?v=' + encodeURIComponent(renderedAt) : '';
  return `/api/users/${userID}/spartan/${name}${version}`;
};

/** The address of a player's first-person arms (their render's `fp-arms`), versioned by the render's time as the model is; null when the render has none (made before the arms were). */
export const firstPersonArmsUrl = (userID: number, files: readonly string[], renderedAt: string | null): string | null => {
  if (!files.includes('fp-arms')) return null;
  const version = renderedAt ? '?v=' + encodeURIComponent(renderedAt) : '';
  return `/api/users/${userID}/spartan/fp-arms${version}`;
};

/** How long to wait before asking again for clips the server did not have, when it does not say; and the longest waited, in seconds. */
const askAgainAfter = 30;
const askAgainAtMost = 300;

/** The seconds a "not ready yet" answer says to wait (its Retry-After), within reason. */
const waitOf = (error: HttpErrorResponse): number => {
  const said = error.headers.get('Retry-After');
  const seconds = said === null ? Number.NaN : Number(said);
  return Number.isFinite(seconds) ? Math.min(Math.max(seconds, 0), askAgainAtMost) : askAgainAfter;
};

/** A file the server keeps for the theater: the file, or (not ready yet) the seconds to wait before asking again, or null when there is none to be had. */
export type ServedFile = Blob | number | null;

/** What the viewer shows: loading, the replay, or that it could not be loaded or read. */
export type MatchReplayState = 'loading' | 'loaded' | 'error';

/** A match's replay file, loaded and made ready to draw. One per viewer (the component provides it). */
@Injectable()
export class MatchReplayStore {
  private readonly api = inject(MatchDetailsService);
  private ball: Blob | null = null;
  private readonly profiles = inject(MyProfileService);
  private readonly animations = inject(SpartanAnimationsService);

  /** The replay to load: the component's inputs. */
  readonly request = new StoreInput<MatchReplayRequest>();

  /** The replay, loaded again for another match or decode. A file in a format this page doesn't read fails the load. */
  private readonly file = resourceView(rxResource({
    params: () => this.request.value(),
    stream: ({ params }) => this.api.getMatchReplay({ matchID: params.matchID, v: params.version }).pipe(
      switchMap(blob => from(blob.text())),
      map(text => readReplay(JSON.parse(text) as ReplayFile)),
    ),
  }), null);

  readonly replay = this.file.value;

  /** The players whose Spartans to look for: handed over when the viewer is asked to show them (they are large files). */
  readonly spartanUsers = new StoreInput<readonly ReplayUser[] | undefined>();

  private readonly models = resourceView(rxResource({
    params: () => this.spartanUsers.value(),
    stream: ({ params }) => params.length === 0 ? of([]) : forkJoin(params.map(user =>
      this.profiles.getUserSpartan({ userId: user.userID }).pipe(
        map(profile => {
          const url = theaterModelUrl(user.userID, profile.files, profile.renderedAt);
          // The phone copy: a tenth of the model's size or less, so everyone stands there as themselves long before the models are here
          const first = theaterModelUrl(user.userID, profile.files.filter(file => file === 'glb-phone'), profile.renderedAt, true);
          return url ? { xuid: user.xuid, url, first: first === url ? null : first, arms: firstPersonArmsUrl(user.userID, profile.files, profile.renderedAt) } : null;
        }),
        // One player's Spartan that cannot be read leaves only them a figure
        catchError(() => of(null)),
      ))).pipe(map(found => found.filter((s): s is ReplaySpartan => s !== null))),
  }), [] as ReplaySpartan[]);

  /** The players who have a rendered Spartan, with its model's address; none until asked for and found. */
  readonly spartans = this.models.value;
  /** Whether the Spartans are being looked for. */
  readonly spartansLoading = this.models.isLoading;

  /**
   * The game's own clips for a weapon class, or those every Spartan shares (`shared`): the file; or, while the server has none to give yet (a 503), the seconds
   * to wait before asking again; or null when there are none to be had.
   */
  clips(weapon: ClipsFile): Promise<ServedFile> {
    return firstValueFrom(this.animations.getSpartanAnimations({ weaponClass: weapon }).pipe(
      catchError((error: unknown) => of(error instanceof HttpErrorResponse && error.status === 503 ? waitOf(error) : null)),
    ));
  }

  /** The game's first-person clips for a weapon class, as the clips are: the file, the seconds to wait before asking again, or null. */
  firstPersonClips(weapon: WeaponClass): Promise<ServedFile> {
    return firstValueFrom(this.animations.getFirstPersonAnimations({ weaponClass: weapon }).pipe(
      catchError((error: unknown) => of(error instanceof HttpErrorResponse && error.status === 503 ? waitOf(error) : null)),
    ));
  }

  /** The game's own ball model, as the clips are: the file, or the seconds to wait before asking again, or null when there is none to be had. */
  async ballModel(): Promise<ServedFile> {
    // Once it has come it is kept for the viewer's other scenes (the theater turned from and back to)
    if (this.ball) return this.ball;
    const answer = await firstValueFrom(this.animations.getBallModel().pipe(
      catchError((error: unknown) => of(error instanceof HttpErrorResponse && error.status === 503 ? waitOf(error) : null)),
    ));
    if (answer instanceof Blob) this.ball = answer;
    return answer;
  }

  /** The game's Thruster, or null while the server has none to give: it is not waited for. */
  thruster(): Promise<Blob | null> {
    return firstValueFrom(this.animations.getThrusterModel().pipe(catchError(() => of(null))));
  }

  /** The game's own sounds, or null while the server has none to give: they are not waited for. */
  sounds(): Promise<Blob | null> {
    return firstValueFrom(this.animations.getReplaySounds().pipe(catchError(() => of(null))));
  }

  /** The game's own pictures of its medals, or null while the server has none to give: they are not waited for. */
  medals(): Promise<Blob | null> {
    return firstValueFrom(this.animations.getReplayMedals().pipe(catchError(() => of(null))));
  }

  /** Loading (also before the inputs are handed over), loaded, or failed. */
  readonly state = computed<MatchReplayState>(() => {
    if (this.file.failed())
      return 'error';
    return this.replay() ? 'loaded' : 'loading';
  });
}
