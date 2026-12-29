import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ApplicationRef, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { MatSnackBar } from '@angular/material/snack-bar';
import { SeasonAwardsEditStore } from './seasonAwardsEdit.store';

describe('SeasonAwardsEditStore', () => {
  let store: SeasonAwardsEditStore;
  let http: HttpTestingController;
  let snackBar: jasmine.SpyObj<MatSnackBar>;

  beforeEach(() => {
    snackBar = jasmine.createSpyObj('MatSnackBar', ['open']);
    TestBed.configureTestingModule({
      providers: [SeasonAwardsEditStore, provideHttpClient(withXhr()), provideHttpClientTesting(), { provide: MatSnackBar, useValue: snackBar }],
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
  });

  it('gives an award, says so, and reads the awards again', async () => {
    await load();
    const done = jasmine.createSpy('done');
    store.give({ name: 'Best Duo', winners: [{ userID: 5, teamID: null, value: null }] }, done);
    const give = http.expectOne({ method: 'POST', url: '/api/seasons/12/awards' });
    expect(give.request.body).toEqual({ name: 'Best Duo', winners: [{ userID: 5, teamID: null, value: null }] });
    give.flush(null, { status: 204, statusText: 'No Content' });
    expect(snackBar.open).toHaveBeenCalledWith('Gave Best Duo, as a draft');
    expect(done).toHaveBeenCalled();
    http.expectOne('/api/seasons/12/awards/staff').flush([]);
    http.expectOne('/api/seasons/12/awards/suggestions').flush([]);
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
    const change = http.expectOne(r => r.method === 'PUT' && r.url === '/api/seasons/12/awards');
    expect(change.request.params.get('name')).toBe('MVP');
    change.flush(null, { status: 204, statusText: 'No Content' });
    http.expectOne('/api/seasons/12/awards/staff').flush([]);
    http.expectOne('/api/seasons/12/awards/suggestions').flush([]);

    store.remove('Finals MVP');
    const remove = http.expectOne(r => r.method === 'DELETE' && r.url === '/api/seasons/12/awards');
    expect(remove.request.params.get('name')).toBe('Finals MVP');
    remove.flush(null, { status: 204, statusText: 'No Content' });
    http.expectOne('/api/seasons/12/awards/staff').flush([]);
    http.expectOne('/api/seasons/12/awards/suggestions').flush([]);

    store.arrange(['B', 'A']);
    const order = http.expectOne({ method: 'PUT', url: '/api/seasons/12/awards/order' });
    expect(order.request.body).toEqual({ names: ['B', 'A'] });
    order.flush(null, { status: 204, statusText: 'No Content' });
    http.expectOne('/api/seasons/12/awards/staff').flush([]);
    http.expectOne('/api/seasons/12/awards/suggestions').flush([]);
  });

  it('publishes and takes back, and says which awards it was', async () => {
    await load();
    store.publish([]);
    http.expectOne({ method: 'POST', url: '/api/seasons/12/awards/publish' }).flush({ names: ['MVP', 'Best Duo'] });
    expect(snackBar.open).toHaveBeenCalledWith('Published MVP, Best Duo');
    http.expectOne('/api/seasons/12/awards/staff').flush([]);
    http.expectOne('/api/seasons/12/awards/suggestions').flush([]);

    store.withdraw(['MVP']);
    http.expectOne({ method: 'POST', url: '/api/seasons/12/awards/withdraw' }).flush({ names: [] });
    expect(snackBar.open).toHaveBeenCalledWith('No published award was left to take back');
    http.expectOne('/api/seasons/12/awards/staff').flush([]);
    http.expectOne('/api/seasons/12/awards/suggestions').flush([]);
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
});
