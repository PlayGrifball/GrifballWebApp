import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ApplicationRef, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { MatSnackBar } from '@angular/material/snack-bar';
import { LiveService, type LiveMessage } from '@core/live/live.service';
import { LIVE_RELOAD_MS } from '@core/live/liveReload';
import { SeasonAwardsEditStore } from './seasonAwardsEdit.store';

/** The live service as the store sees it: who watches what, and a message to send them. */
class FakeLive {
  private readonly watching: { topics: readonly string[], listener: (message: LiveMessage) => void }[] = [];

  watch(topics: readonly string[], listener: (message: LiveMessage) => void): () => void {
    this.watching.push({ topics, listener });
    return () => undefined;
  }

  send(message: LiveMessage): void {
    for (const watch of this.watching.filter(w => message.topic !== null && w.topics.includes(message.topic)))
      watch.listener(message);
  }
}

describe('SeasonAwardsEditStore', () => {
  let live: FakeLive;
  let store: SeasonAwardsEditStore;
  let http: HttpTestingController;
  let snackBar: jasmine.SpyObj<MatSnackBar>;

  beforeEach(() => {
    snackBar = jasmine.createSpyObj('MatSnackBar', ['open']);
    live = new FakeLive();
    TestBed.configureTestingModule({
      providers: [SeasonAwardsEditStore, provideHttpClient(withXhr()), provideHttpClientTesting(), { provide: MatSnackBar, useValue: snackBar }, { provide: LiveService, useValue: live }],
    });
    store = TestBed.inject(SeasonAwardsEditStore);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  const settle = () => TestBed.inject(ApplicationRef).whenStable();

  /** Opens the store on season 12 and answers its three reads. */
  async function load(): Promise<void> {
    store.seasonID.use(signal(12));
    TestBed.tick();
    http.expectOne('/api/seasons/12/awards/staff').flush([{ name: 'MVP', isPublished: false, givenByStaff: true, winners: [] }]);
    http.expectOne('/api/seasons/12/awards/suggestions').flush([{ name: 'Most Kills', basis: 'Kills: 9', winners: [] }]);
    http.expectOne('/api/seasons/12/teams').flush([{ teamID: 3, teamName: 'Red' }]);
    http.expectOne('/api/seasons/12/awards/voting').flush({ stage: 'NotOpened', openedAt: null, closesAt: null, awards: [{ name: 'MVP', candidates: 'Player' }] });
    await settle();
  }

  it("loads the season's awards, the suggestions and the teams", async () => {
    store.seasonID.use(signal(12));
    TestBed.tick();
    expect(store.firstLoad()).toBeTrue();
    await load();
    expect(store.firstLoad()).toBeFalse();
    expect(store.awards().map(a => a.name)).toEqual(['MVP']);
    expect(store.suggestions().map(s => s.name)).toEqual(['Most Kills']);
    expect(store.teams().map(t => t.teamID)).toEqual([3]);
    expect(store.votingState()!.awards.map(a => a.name)).toEqual(['MVP']);
  });

  /** The awards and the suggestions are read again after a change. */
  async function reloaded(): Promise<void> {
    TestBed.tick();
    await Promise.resolve();
    http.expectOne('/api/seasons/12/awards/staff').flush([]);
    http.expectOne('/api/seasons/12/awards/suggestions').flush([]);
    http.expectOne('/api/seasons/12/awards/voting').flush({ stage: 'NotOpened', openedAt: null, closesAt: null, awards: [] });
  }

  it('gives an award, says so, and reads the awards again', async () => {
    await load();
    const done = jasmine.createSpy('done');
    store.give({ name: 'Best Duo', winners: [{ userID: 5, teamID: null, value: null }] }, done);
    const give = http.expectOne({ method: 'POST', url: '/api/seasons/12/awards' });
    expect(give.request.body).toEqual({ name: 'Best Duo', winners: [{ userID: 5, teamID: null, value: null }] });
    give.flush(null, { status: 204, statusText: 'No Content' });
    expect(snackBar.open).toHaveBeenCalledWith('Gave Best Duo, as a draft');
    expect(done).toHaveBeenCalled();
    await reloaded();
  });

  it("says the API's reason when a change is refused", async () => {
    await load();
    store.give({ name: 'MVP', winners: [] });
    http.expectOne({ method: 'POST', url: '/api/seasons/12/awards' })
      .flush({ detail: 'The season has an award called MVP already.' }, { status: 400, statusText: 'Bad Request' });
    expect(snackBar.open).toHaveBeenCalledWith('The season has an award called MVP already.');
    expect(store.busy()).toBeFalse();
  });

  it('changes and removes an award by its name, and puts the awards in order', async () => {
    await load();
    store.change('MVP', { name: 'Finals MVP', winners: [] });
    const change = http.expectOne(r => r.method === 'POST' && r.url === '/api/seasons/12/awards/change');
    expect(change.request.params.get('name')).toBe('MVP');
    change.flush(null, { status: 204, statusText: 'No Content' });
    await reloaded();

    store.remove('Finals MVP');
    const remove = http.expectOne(r => r.method === 'POST' && r.url === '/api/seasons/12/awards/remove');
    expect(remove.request.params.get('name')).toBe('Finals MVP');
    remove.flush(null, { status: 204, statusText: 'No Content' });
    await reloaded();

    store.arrange(['B', 'A']);
    const order = http.expectOne({ method: 'POST', url: '/api/seasons/12/awards/order' });
    expect(order.request.body).toEqual({ names: ['B', 'A'] });
    order.flush(null, { status: 204, statusText: 'No Content' });
    await reloaded();
  });

  it('publishes and takes back, and says which awards it was', async () => {
    await load();
    store.publish([]);
    http.expectOne({ method: 'POST', url: '/api/seasons/12/awards/publish' }).flush({ names: ['MVP', 'Best Duo'] });
    expect(snackBar.open).toHaveBeenCalledWith('Published MVP, Best Duo');
    await reloaded();

    store.withdraw(['MVP']);
    http.expectOne({ method: 'POST', url: '/api/seasons/12/awards/withdraw' }).flush({ names: [] });
    expect(snackBar.open).toHaveBeenCalledWith('No published award was left to take back');
    await reloaded();
  });

  it('offers only the players with an Xbox account, a few, once a term is long enough', () => {
    store.find('a');
    http.expectNone(r => r.url.includes('search'));
    expect(store.candidates()).toEqual([]);

    store.find('plasma');
    const search = http.expectOne(r => r.url.startsWith('/api/search'));
    search.flush({ players: [{ userID: 1, name: 'Plasma Pete', kind: 'Xbox' }, { userID: 2, name: 'Plasma Archive', kind: 'Archive' }], teams: [], seasons: [] });
    expect(store.candidates().map(c => c.userID)).toEqual([1]);
    store.clearCandidates();
    expect(store.candidates()).toEqual([]);
  });

  it('reads the awards again when they change for another', async () => {
    jasmine.clock().install();
    spyOn(Math, 'random').and.returnValue(0);
    try {
      await load();
      live.send({ topic: 'staff:awards', data: null });
      jasmine.clock().tick(LIVE_RELOAD_MS);
    } finally {
      jasmine.clock().uninstall();
    }
    await reloaded();
    expect(store.awards()).toEqual([]);
  });

  it('offers nobody when the search fails', () => {
    store.find('plasma');
    http.expectOne(r => r.url.startsWith('/api/search')).flush(null, { status: 500, statusText: 'Error' });
    expect(store.candidates()).toEqual([]);
  });

  it('says when there was no draft to publish and nothing to take back', async () => {
    await load();
    store.publish([]);
    http.expectOne({ method: 'POST', url: '/api/seasons/12/awards/publish' }).flush({ names: [] });
    expect(snackBar.open).toHaveBeenCalledWith('No draft was left to publish');
    await reloaded();

    store.withdraw([]);
    http.expectOne({ method: 'POST', url: '/api/seasons/12/awards/withdraw' }).flush({ names: ['MVP'] });
    expect(snackBar.open).toHaveBeenCalledWith('Back to drafts: MVP');
    await reloaded();
  });

  it('sets up, opens, moves the closing time of and closes the voting, and says so', async () => {
    await load();
    store.setUpVote('Rookie', 'Team');
    const setUp = http.expectOne({ method: 'POST', url: '/api/seasons/12/awards/voting/awards' });
    expect(setUp.request.body).toEqual({ name: 'Rookie', candidates: 'Team' });
    setUp.flush(null, { status: 204, statusText: 'No Content' });
    expect(snackBar.open).toHaveBeenCalledWith('Put Rookie to the vote');
    await reloaded();

    store.openVoting('2026-12-31T20:00:00.000Z');
    const open = http.expectOne({ method: 'POST', url: '/api/seasons/12/awards/voting/open' });
    expect(open.request.body).toEqual({ closesAt: '2026-12-31T20:00:00.000Z' });
    open.flush(null, { status: 204, statusText: 'No Content' });
    await reloaded();

    store.changeVotingClose('2027-01-02T20:00:00.000Z');
    http.expectOne({ method: 'POST', url: '/api/seasons/12/awards/voting/closes' }).flush(null, { status: 204, statusText: 'No Content' });
    await reloaded();

    store.reopenVoting('2027-01-03T20:00:00.000Z', true);
    const reopen = http.expectOne({ method: 'POST', url: '/api/seasons/12/awards/voting/reopen' });
    expect(reopen.request.body).toEqual({ closesAt: '2027-01-03T20:00:00.000Z', confirmAnnounced: true });
    reopen.flush(null, { status: 204, statusText: 'No Content' });
    await reloaded();

    store.closeVoting();
    http.expectOne({ method: 'POST', url: '/api/seasons/12/awards/voting/close' }).flush(null, { status: 204, statusText: 'No Content' });
    expect(snackBar.open).toHaveBeenCalledWith('Voting is closed: the winners are drafts');
    await reloaded();

    store.removeVote('MVP');
    const remove = http.expectOne(r => r.method === 'POST' && r.url === '/api/seasons/12/awards/voting/awards/remove');
    expect(remove.request.params.get('name')).toBe('MVP');
    remove.flush(null, { status: 204, statusText: 'No Content' });
    await reloaded();
  });
});
