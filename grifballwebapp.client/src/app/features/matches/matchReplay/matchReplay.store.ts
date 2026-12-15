import { computed, inject, Injectable } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { MatchDetailsService } from '@api/services/match-details.service';
import { resourceView } from '@shared/resourceView';
import { StoreInput } from '@shared/storeInput';
import { from, map, switchMap } from 'rxjs';
import { readReplay, ReplayFile } from './replayFile';

/** Which replay to load: the match's, as decoded at `version` (the match's `replay.decodedAt`, which names the file). */
export interface MatchReplayRequest {
  matchID: string,
  version: string,
}

/** What the viewer shows: loading, the replay, or that it could not be loaded or read. */
export type MatchReplayState = 'loading' | 'loaded' | 'error';

/** A match's replay file, loaded and made ready to draw. One per viewer (the component provides it). */
@Injectable()
export class MatchReplayStore {
  private readonly api = inject(MatchDetailsService);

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

  /** Loading (also before the inputs are handed over), loaded, or failed. */
  readonly state = computed<MatchReplayState>(() => {
    if (this.file.failed())
      return 'error';
    return this.replay() ? 'loaded' : 'loading';
  });
}
