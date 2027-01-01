import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import type { MyAwardVotingDto } from '@api/models';
import { AwardVotingComponent, isChosen } from './awardVoting.component';
import { AwardVotingStore } from './awardVoting.store';

describe('AwardVotingComponent', () => {
  let fixture: ComponentFixture<AwardVotingComponent>;
  let store: jasmine.SpyObj<AwardVotingStore>;
  const voting = signal<MyAwardVotingDto | null>(null);
  const signedOut = signal(false);

  const open = (canVote: boolean): MyAwardVotingDto => ({
    stage: 'Open', closesAt: '2026-12-31T20:00:00Z', canVote, leftOff: [], awards: [
      { name: 'MVP', candidates: 'Player', myUserID: 8, myTeamID: null, options: [
        { userID: 7, teamID: 3, name: 'Pete', teamName: 'Red' }, { userID: 8, teamID: 4, name: 'Bri', teamName: 'Blue' }] },
      { name: 'Best Team', candidates: 'Team', myUserID: null, myTeamID: null, options: [{ userID: null, teamID: 3, name: 'Red', teamName: null }] },
    ],
  });

  const el = () => fixture.nativeElement as HTMLElement;

  beforeEach(() => {
    voting.set(null);
    signedOut.set(false);
    store = jasmine.createSpyObj<AwardVotingStore>('AwardVotingStore', ['cast'], {
      seasonID: { use: () => undefined } as never, voting, firstLoad: signal(false), failed: signal(false), signedOut, saving: signal(null),
    });
    TestBed.configureTestingModule({ providers: [provideRouter([])] });
    TestBed.overrideComponent(AwardVotingComponent, { set: { providers: [{ provide: AwardVotingStore, useValue: store }] } });
    fixture = TestBed.createComponent(AwardVotingComponent);
    fixture.componentRef.setInput('seasonID', 12);
  });

  it('lists the open awards with the player\'s own choice marked', () => {
    voting.set(open(true));
    fixture.detectChanges();
    expect(Array.from(el().querySelectorAll('legend')).map(l => l.textContent!.trim())).toEqual(['MVP · a player', 'Best Team · a team']);
    const radios = Array.from(el().querySelectorAll<HTMLInputElement>('input[type=radio]'));
    expect(radios.map(r => r.checked)).toEqual([false, true, false]);
  });

  it('only picks on a change (arrow keys move through the options), and casts the vote on Save', () => {
    voting.set(open(true));
    fixture.detectChanges();
    const radios = () => Array.from(el().querySelectorAll<HTMLInputElement>('input[type=radio]'));

    radios()[0].dispatchEvent(new Event('change'));
    fixture.detectChanges();
    expect(store.cast).not.toHaveBeenCalled();
    expect(radios().map(r => r.checked)).toEqual([true, false, false]);

    const save = el().querySelector<HTMLButtonElement>('button[aria-label="Save vote for MVP"]')!;
    save.click();
    expect((store.cast as jasmine.Spy).calls.allArgs()).toEqual([[open(true).awards[0], open(true).awards[0].options[0], jasmine.any(Function)]]);
  });

  it('shows the saved vote again when the vote is refused', () => {
    voting.set(open(true));
    store.cast.and.callFake(((...args: unknown[]) => (args[2] as ((saved: boolean) => void) | undefined)?.(false)) as never);
    fixture.detectChanges();
    const radios = () => Array.from(el().querySelectorAll<HTMLInputElement>('input[type=radio]'));

    radios()[0].dispatchEvent(new Event('change'));
    fixture.detectChanges();
    el().querySelector<HTMLButtonElement>('button[aria-label="Save vote for MVP"]')!.click();
    fixture.detectChanges();

    expect(radios().map(r => r.checked)).toEqual([false, true, false]);
  });

  it('casts nothing when nothing is picked', () => {
    voting.set(open(true));
    fixture.detectChanges();

    fixture.componentInstance.save(open(true).awards[1]);

    expect(store.cast).not.toHaveBeenCalled();
  });

  it('says which awards staff decided, so are not on this ballot', () => {
    voting.set({ ...open(true), leftOff: ['Rookie'] });
    fixture.detectChanges();

    expect(el().textContent).toContain('Rookie was decided by staff');
  });

  it('finds a player by what is typed', () => {
    voting.set(open(true));
    fixture.detectChanges();
    const filter = el().querySelector<HTMLInputElement>('input[type=text]')!;
    filter.value = 'bri';
    filter.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    expect(Array.from(el().querySelectorAll('.vote-option')).map(o => o.textContent!.trim())).toEqual(['Bri (Blue)']);
  });

  it('tells one who is not on a roster that they can only look, with the choices off', () => {
    voting.set(open(false));
    fixture.detectChanges();
    expect(el().textContent).toContain('Only the season\'s players');
    expect(el().querySelector('fieldset')!.disabled).toBeTrue();
  });

  it('says so when voting is closed, not opened, or the visitor is signed out', () => {
    voting.set({ stage: 'Closed', closesAt: null, canVote: false, leftOff: [], awards: [] });
    fixture.detectChanges();
    expect(el().textContent).toContain('is closed');
    voting.set({ stage: 'NotOpened', closesAt: null, canVote: false, leftOff: [], awards: [] });
    fixture.detectChanges();
    expect(el().textContent).toContain('has not opened');
    signedOut.set(true);
    fixture.detectChanges();
    expect(el().textContent).toContain('Sign in to vote');
  });

  it('knows a player\'s or a team\'s choice', () => {
    const award = open(true).awards;
    expect(isChosen(award[0], award[0].options[1])).toBeTrue();
    expect(isChosen(award[0], award[0].options[0])).toBeFalse();
    expect(isChosen({ ...award[1], myTeamID: 3 }, award[1].options[0])).toBeTrue();
    expect(isChosen(award[1], award[1].options[0])).toBeFalse();
  });
});
