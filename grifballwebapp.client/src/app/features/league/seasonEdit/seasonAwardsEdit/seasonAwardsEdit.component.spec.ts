import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import type { AwardVotingDto, StaffSeasonAwardDto } from '@api/models';
import { SeasonAwardsEditComponent, swap } from './seasonAwardsEdit.component';
import { SeasonAwardsEditStore } from './seasonAwardsEdit.store';

describe('SeasonAwardsEditComponent', () => {
  let fixture: ComponentFixture<SeasonAwardsEditComponent>;
  let store: jasmine.SpyObj<SeasonAwardsEditStore>;

  const winner = (name: string, userID: number | null = 7, teamID: number | null = null, teamName: string | null = null, value: string | null = null) =>
    ({ userID, teamID, name, teamName, value });
  const awards: StaffSeasonAwardDto[] = [
    { name: 'MVP', isPublished: true, givenByStaff: true, winners: [winner('Pete', 7, 3, 'Red')] },
    { name: 'Best Duo', isPublished: false, givenByStaff: true, winners: [winner('Bri', 8), winner('Wes', 9, null, null, '#1')] },
    { name: 'Finals MVP', isPublished: true, givenByStaff: false, winners: [winner('Old Timer')] },
  ];

  const el = () => fixture.nativeElement as HTMLElement;
  const button = (label: string) => el().querySelector<HTMLButtonElement>(`button[aria-label="${label}"]`)!;
  const text = (button: string) => Array.from(el().querySelectorAll('button')).find(b => b.textContent!.trim() === button)!;

  const votes = signal<AwardVotingDto | null>({ stage: 'NotOpened', openedAt: null, closesAt: null, closedAt: null, isCounted: false, isSeasonOver: true, seasonEndsAt: '2026-12-01T00:00:00Z', isReopened: false, announcedWinners: [], leftOff: [], awards: [{ name: 'Rookie', candidates: 'Team' }] });

  beforeEach(() => {
    votes.set({ stage: 'NotOpened', openedAt: null, closesAt: null, closedAt: null, isCounted: false, isSeasonOver: true, seasonEndsAt: '2026-12-01T00:00:00Z', isReopened: false, announcedWinners: [], leftOff: [], awards: [{ name: 'Rookie', candidates: 'Team' }] });
    store = jasmine.createSpyObj<SeasonAwardsEditStore>('SeasonAwardsEditStore', ['give', 'change', 'remove', 'arrange', 'publish', 'withdraw', 'find', 'clearCandidates', 'setUpVote', 'removeVote', 'openVoting', 'changeVotingClose', 'closeVoting', 'reopenVoting'], {
      seasonID: { use: () => undefined, value: signal(12) } as never,
      awards: signal(awards), firstLoad: signal(false), failed: signal(false), suggestions: signal([
        { name: 'Most Kills', basis: 'Kills: 134', winners: [winner('Sisum', 10, 4, 'Blue', '134')] },
      ]),
      votingState: votes,
      teams: signal([{ teamID: 3, teamName: 'Red' }]) as never, busy: signal(false), candidates: signal([]),
    });
    TestBed.configureTestingModule({ providers: [provideRouter([])] });
    TestBed.overrideComponent(SeasonAwardsEditComponent, { set: { providers: [{ provide: SeasonAwardsEditStore, useValue: store }] } });
    fixture = TestBed.createComponent(SeasonAwardsEditComponent);
    fixture.componentRef.setInput('seasonID', 12);
    fixture.detectChanges();
  });

  it("lists the awards staff gave with their state, and the archive's apart", () => {
    const names = Array.from(el().querySelectorAll('.awards-item__name')).map(n => n.textContent!.trim());
    expect(names).toEqual(['Rookie', 'MVP', 'Best Duo', 'Most Kills', 'Finals MVP']);
    expect(Array.from(el().querySelectorAll('.awards-pill')).map(p => p.textContent!.trim())).toEqual(['Published', 'Draft']);
    expect(el().textContent).toContain('Only the historical import changes these.');
  });

  it('publishes one draft, or every draft, and takes a published award back', () => {
    button('Publish Best Duo').click();
    expect(store.publish).toHaveBeenCalledWith(['Best Duo']);
    text('Publish the draft').click();
    expect(store.publish).toHaveBeenCalledWith([]);
    button('Take back MVP to a draft').click();
    expect(store.withdraw).toHaveBeenCalledWith(['MVP']);
    button('Remove MVP').click();
    expect(store.remove).toHaveBeenCalledWith('MVP');
  });

  it('moves an award by sending the new order of staff\'s awards', () => {
    button('Move MVP down').click();
    expect(store.arrange).toHaveBeenCalledWith(['Best Duo', 'MVP']);
    expect(button('Move MVP up').disabled).toBeTrue();
  });

  it('starts from a suggestion and gives it as the form says', () => {
    button('Start the award Most Kills from this').click();
    fixture.detectChanges();
    expect(el().querySelector<HTMLInputElement>('form[aria-labelledby=award-form-title] input[type=text]')!.value).toBe('Most Kills');
    el().querySelector('form[aria-labelledby=award-form-title]')!.dispatchEvent(new Event('submit'));
    expect(store.give).toHaveBeenCalledWith({ name: 'Most Kills', winners: [{ userID: 10, teamID: 4, value: '134' }] }, jasmine.any(Function));
  });

  it('edits an award by its old name, with a team added and a winner taken off', () => {
    button('Edit Best Duo').click();
    fixture.detectChanges();
    button('Remove Bri').click();
    fixture.componentInstance.addTeam(3);
    fixture.detectChanges();
    el().querySelector('form[aria-labelledby=award-form-title]')!.dispatchEvent(new Event('submit'));
    expect(store.change).toHaveBeenCalledWith('Best Duo', { name: 'Best Duo', winners: [{ userID: 9, teamID: null, value: '#1' }, { userID: null, teamID: 3, value: null }] }, jasmine.any(Function));
  });

  it('shows the closing time open voting has, for staff to move', () => {
    votes.set({ stage: 'Open', openedAt: '2026-12-20T00:00:00Z', closesAt: '2026-12-31T20:00:00Z', closedAt: null, isCounted: false, isSeasonOver: true, seasonEndsAt: '2026-12-01T00:00:00Z', isReopened: false, announcedWinners: [], leftOff: [], awards: [{ name: 'Rookie', candidates: 'Team' }] });
    fixture.detectChanges();

    expect(fixture.componentInstance.closes.value).toMatch(/^2026-12-(31|30)T\d\d:\d\d$/);
  });

  it('adds a player once, reorders and drops winners, and closes the form on cancel', () => {
    const component = fixture.componentInstance;
    component.newAward();
    component.addPlayer({ userID: 5, name: 'Ann' } as never);
    component.addPlayer({ userID: 5, name: 'Ann' } as never);
    component.addPlayer({ userID: 6, name: 'Bo' } as never);
    component.moveWinner(0, 1);
    expect(component.winners().map(w => w.label)).toEqual(['Bo', 'Ann']);
    component.removeWinner(0);
    expect(component.winners().map(w => w.label)).toEqual(['Ann']);
    expect(store.clearCandidates).toHaveBeenCalledTimes(3);
    component.cancel();
    expect(component.formOpen()).toBeFalse();
  });

  it('will not save an award with no winner', () => {
    text('Add an award').click();
    fixture.detectChanges();
    fixture.componentInstance.name.setValue('Rookie');
    fixture.detectChanges();
    expect(el().querySelector<HTMLButtonElement>('form[aria-labelledby=award-form-title] button[type=submit]')!.disabled).toBeTrue();
  });

  it('lists the awards put to the vote first, and takes one off before voting opens', () => {
    expect(el().querySelector('.awards-item__name')!.textContent).toBe('Rookie');
    expect(el().textContent).toContain('a team wins it');
    button('Remove Rookie from the ballot').click();
    expect(store.removeVote).toHaveBeenCalledWith('Rookie');
  });

  it('opens voting with a closing time, and then moves it or closes voting now', () => {
    const closes = el().querySelector<HTMLInputElement>('input[type=datetime-local]')!;
    expect(text('Open voting').disabled).toBeTrue();
    fixture.componentInstance.closes.setValue('2026-12-31T20:00');
    fixture.detectChanges();
    text('Open voting').click();
    expect(store.openVoting).toHaveBeenCalledWith(new Date('2026-12-31T20:00').toISOString());
    expect(closes).not.toBeNull();

    votes.set({ stage: 'Open', openedAt: '2026-12-20T00:00:00Z', closesAt: '2026-12-31T20:00:00Z', closedAt: null, isCounted: false, isSeasonOver: true, seasonEndsAt: '2026-12-01T00:00:00Z', isReopened: false, announcedWinners: [], leftOff: [], awards: [{ name: 'Rookie', candidates: 'Team' }] });
    fixture.detectChanges();
    expect(el().textContent).toContain('Voting is open until');
    expect(el().querySelector('button[aria-label="Remove Rookie from the ballot"]')).toBeNull();
    text('Change the closing time').click();
    expect(store.changeVotingClose).toHaveBeenCalled();
    spyOn(window, 'confirm').and.returnValue(true);
    text('Close voting now').click();
    expect(store.closeVoting).toHaveBeenCalled();
  });

  it('asks before closing the vote, and says it can be reopened', () => {
    votes.set({ stage: 'Open', openedAt: '2026-12-20T00:00:00Z', closesAt: '2026-12-31T20:00:00Z', closedAt: null, isCounted: false, isSeasonOver: true, seasonEndsAt: '2026-12-01T00:00:00Z', isReopened: false, announcedWinners: [], leftOff: [], awards: [{ name: 'Rookie', candidates: 'Team' }] });
    fixture.detectChanges();
    const confirm = spyOn(window, 'confirm').and.returnValue(false);

    text('Close voting now').click();
    expect(store.closeVoting).not.toHaveBeenCalled();
    expect(confirm).toHaveBeenCalledWith(jasmine.stringContaining('You can reopen the vote later'));

    confirm.and.returnValue(true);
    text('Close voting now').click();
    expect(store.closeVoting).toHaveBeenCalledTimes(1);
  });

  it('puts a new award to the vote, a player\'s or a team\'s', () => {
    fixture.componentInstance.voteName.setValue('Best Duo');
    fixture.componentInstance.setVoteKind('Team');
    el().querySelector<HTMLFormElement>('form.awards-vote-form')!.dispatchEvent(new Event('submit'));
    expect(store.setUpVote).toHaveBeenCalledWith('Best Duo', 'Team', jasmine.any(Function));
  });

  it('puts no nameless award to the vote, takes one off by name, and counts voting nobody has counted', () => {
    const component = fixture.componentInstance;
    component.voteName.setValue('');
    component.setUpVote(new Event('submit'));
    expect(store.setUpVote).not.toHaveBeenCalled();

    component.removeVote('Rookie');
    expect(store.removeVote).toHaveBeenCalledWith('Rookie');
    component.countVoting();
    expect(store.closeVoting).toHaveBeenCalledTimes(1);
  });

  it('sets a winner\'s value, offers a team once, and saves nothing without a name', () => {
    const component = fixture.componentInstance;
    component.newAward();
    component.addTeam(3);
    component.addTeam(3);
    component.addTeam(99);
    component.setValue(0, ' 12 ');
    component.save(new Event('submit'));
    expect(store.give).not.toHaveBeenCalled();

    component.name.setValue('Best Team');
    component.save(new Event('submit'));
    expect(store.give).toHaveBeenCalledWith({ name: 'Best Team', winners: [{ userID: null, teamID: 3, value: '12' }] }, jasmine.any(Function));
  });

  const closed = (announcedWinners: string[]): AwardVotingDto => ({ stage: 'Closed', openedAt: '2026-12-20T00:00:00Z', closesAt: '2026-12-31T20:00:00Z', closedAt: '2026-12-31T20:00:00Z', isCounted: true,
    isSeasonOver: true, seasonEndsAt: '2026-12-01T00:00:00Z', isReopened: false, announcedWinners, leftOff: [], awards: [{ name: 'MVP', candidates: 'Player' }] });

  it('locks opening and publishing until the season is over, and says when that is', () => {
    votes.set({ ...votes()!, isSeasonOver: false, seasonEndsAt: '2027-03-01T12:00:00Z' });
    fixture.componentInstance.closes.setValue('2027-03-02T20:00');
    fixture.detectChanges();

    expect(el().textContent).toContain('unlock when the season is over');
    expect(el().textContent).toContain('Mar 1, 2027');
    expect(text('Open voting').disabled).toBeTrue();
    expect(button('Publish Best Duo').disabled).toBeTrue();
    expect(text('Publish the draft').disabled).toBeTrue();
  });

  it('reopens closed voting, after a warning when winners are announced', () => {
    votes.set(closed([]));
    fixture.componentInstance.closes.setValue('2027-01-05T20:00');
    fixture.detectChanges();
    const confirm = spyOn(window, 'confirm').and.returnValue(false);

    text('Reopen voting').click();
    expect(confirm).not.toHaveBeenCalled();
    expect(store.reopenVoting).toHaveBeenCalledWith(new Date('2027-01-05T20:00').toISOString(), false);

    votes.set(closed(['MVP']));
    fixture.detectChanges();
    text('Reopen voting').click();
    expect(confirm).toHaveBeenCalledWith(jasmine.stringContaining('announced already'));
    expect(store.reopenVoting).toHaveBeenCalledTimes(1);

    confirm.and.returnValue(true);
    text('Reopen voting').click();
    expect(store.reopenVoting).toHaveBeenCalledWith(jasmine.any(String), true);
  });

  it('does not reopen without a closing time', () => {
    votes.set(closed([]));
    fixture.detectChanges();

    fixture.componentInstance.reopenVoting();

    expect(store.reopenVoting).not.toHaveBeenCalled();
  });

  it('offers no way to close a reopened vote by hand, and says why', () => {
    votes.set({ ...closed([]), stage: 'Open', closedAt: null, isCounted: false, isReopened: true });
    fixture.detectChanges();

    expect(text('Close voting now')).toBeUndefined();
    expect(el().textContent).toContain('can\'t be closed by hand');
    expect(text('Change the closing time')).toBeDefined();
  });

  it('says which awards a reopened vote leaves off, and why', () => {
    votes.set({ ...closed([]), stage: 'Open', closedAt: null, isCounted: false, isReopened: true, leftOff: ['MVP'] });
    fixture.detectChanges();

    expect(el().textContent).toContain('Left off the ballot: MVP');
    expect(el().textContent).toContain('by hand');
  });

  it('takes a missed award while reopened voting is open', () => {
    votes.set({ ...closed([]), stage: 'Open', closedAt: null, isCounted: false, isReopened: true });
    fixture.detectChanges();

    expect(el().querySelector('form.awards-vote-form')).not.toBeNull();
  });

  it('swaps two places of a list, and leaves it as it is for one outside it', () => {
    expect(swap([1, 2, 3], 0, 1)).toEqual([2, 1, 3]);
    expect(swap([1, 2, 3], 2, 3)).toEqual([1, 2, 3]);
    expect(swap([1, 2, 3], -1, 0)).toEqual([1, 2, 3]);
  });
});
