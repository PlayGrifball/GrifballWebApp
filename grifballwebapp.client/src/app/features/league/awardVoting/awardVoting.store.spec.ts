import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ApplicationRef, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { MatSnackBar } from '@angular/material/snack-bar';
import type { MyAwardBallotDto } from '@api/models';
import { AwardVotingStore } from './awardVoting.store';

describe('AwardVotingStore', () => {
  let store: AwardVotingStore;
  let http: HttpTestingController;
  let snackBar: jasmine.SpyObj<MatSnackBar>;

  const ballot = (name: string, candidates: 'Player' | 'Team'): MyAwardBallotDto => ({ name, candidates, options: [], myUserID: null, myTeamID: null });

  beforeEach(() => {
    snackBar = jasmine.createSpyObj('MatSnackBar', ['open']);
    TestBed.configureTestingModule({
      providers: [AwardVotingStore, provideHttpClient(withXhr()), provideHttpClientTesting(), { provide: MatSnackBar, useValue: snackBar }],
    });
    store = TestBed.inject(AwardVotingStore);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  const settle = () => TestBed.inject(ApplicationRef).whenStable();

  it("loads the player's own ballot", async () => {
    store.seasonID.use(signal(12));
    TestBed.tick();
    expect(store.firstLoad()).toBeTrue();
    http.expectOne('/api/seasons/12/voting/mine').flush({ stage: 'Open', closesAt: '2026-12-31T20:00:00Z', canVote: true, leftOff: [], awards: [ballot('MVP', 'Player')] });
    await settle();
    expect(store.voting()!.awards.map(a => a.name)).toEqual(['MVP']);
    expect(store.signedOut()).toBeFalse();
  });

  it('knows a signed-out visitor has no ballot', async () => {
    store.seasonID.use(signal(12));
    TestBed.tick();
    http.expectOne('/api/seasons/12/voting/mine').flush('x', { status: 401, statusText: 'Unauthorized' });
    await settle();
    expect(store.signedOut()).toBeTrue();
    expect(store.voting()).toBeNull();
  });

  it('votes for a player, or a team, says so and reads the ballot again', async () => {
    store.seasonID.use(signal(12));
    TestBed.tick();
    http.expectOne('/api/seasons/12/voting/mine').flush({ stage: 'Open', closesAt: null, canVote: true, leftOff: [], awards: [] });
    await settle();

    store.cast(ballot('MVP', 'Player'), { userID: 7, teamID: 3, name: 'Pete', teamName: 'Red' });
    const player = http.expectOne({ method: 'POST', url: '/api/seasons/12/voting/mine' });
    expect(player.request.body).toEqual({ award: 'MVP', userID: 7, teamID: null });
    player.flush(null, { status: 204, statusText: 'No Content' });
    expect(snackBar.open).toHaveBeenCalledWith('Your vote for MVP is in');
    expect(store.saving()).toBeNull();
    TestBed.tick();
    http.expectOne('/api/seasons/12/voting/mine').flush({ stage: 'Open', closesAt: null, canVote: true, leftOff: [], awards: [] });

    store.cast(ballot('Best Team', 'Team'), { userID: null, teamID: 3, name: 'Red', teamName: null });
    const team = http.expectOne({ method: 'POST', url: '/api/seasons/12/voting/mine' });
    expect(team.request.body).toEqual({ award: 'Best Team', userID: null, teamID: 3 });
    team.flush({ detail: 'Voting on awards is closed.' }, { status: 400, statusText: 'Bad Request' });
    expect(snackBar.open).toHaveBeenCalledWith('Voting on awards is closed.');
    expect(store.saving()).toBeNull();
  });

  it('does nothing for a vote without a season', () => {
    store.cast(ballot('MVP', 'Player'), { userID: 7, teamID: 3, name: 'Pete', teamName: 'Red' });
    http.expectNone(() => true);
    expect(store.saving()).toBeNull();
  });
});
