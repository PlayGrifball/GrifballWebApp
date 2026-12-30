import { signal } from '@angular/core';
import { MatchReplayStore } from './matchReplay.store';
import { readReplay, Replay, ReplayFile } from './replayFile';
import { sampleReplayFile } from './replayFile.testing';
import { ReplayClipCanvas } from './replayClipCanvas';
import { ReplayClips } from './replayClips';
import { ReplayHearing } from './replayHearing';
import { ReplayMedalFeed } from './replayMedalFeed';
import { ReplayFlight } from './replayFlight';
import { ReplayPlayback } from './replayPlayback';

/** What a part of the player needs, with the sample replay (replayFile.testing.ts) loaded; and the replay, to change it. */
export function samplePlayback(overrides: Partial<ReplayFile> = {}) {
  const replay = signal<Replay | null>(readReplay(sampleReplayFile(overrides)));
  return { replay, providers: [ReplayPlayback, ReplayHearing, ReplayMedalFeed, ReplayClipCanvas, ReplayClips, { provide: ReplayFlight, useFactory: () => new ReplayFlight(false) }, { provide: MatchReplayStore, useValue: { replay } }] };
}
