import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import type { StaffSeasonAwardDto } from '@api/models';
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

  beforeEach(() => {
    store = jasmine.createSpyObj<SeasonAwardsEditStore>('SeasonAwardsEditStore', ['give', 'change', 'remove', 'arrange', 'publish', 'withdraw', 'find', 'clearCandidates'], {
      seasonID: { use: () => undefined, value: signal(12) } as never,
      awards: signal(awards), firstLoad: signal(false), failed: signal(false), suggestions: signal([
        { name: 'Most Kills', basis: 'Kills: 134', winners: [winner('Sisum', 10, 4, 'Blue', '134')] },
      ]),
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
    expect(names).toEqual(['MVP', 'Best Duo', 'Most Kills', 'Finals MVP']);
    expect(Array.from(el().querySelectorAll('.awards-pill')).map(p => p.textContent!.trim())).toEqual(['Published', 'Draft']);
    expect(el().textContent).toContain('Only the historical import changes these.');
  });

  it('publishes one draft, or every draft, and takes a published award back', () => {
    button('Publish Best Duo').click();
    expect(store.publish).toHaveBeenCalledWith(['Best Duo']);
    text('Publish the draft').click();
    expect(store.publish).toHaveBeenCalledWith([]);
    button('Take MVP back to a draft').click();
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
    expect(el().querySelector<HTMLInputElement>('input[type=text]')!.value).toBe('Most Kills');
    el().querySelector('form')!.dispatchEvent(new Event('submit'));
    expect(store.give).toHaveBeenCalledWith({ name: 'Most Kills', winners: [{ userID: 10, teamID: 4, value: '134' }] }, jasmine.any(Function));
  });

  it('edits an award by its old name, with a team added and a winner taken off', () => {
    button('Edit Best Duo').click();
    fixture.detectChanges();
    button('Remove Bri').click();
    fixture.componentInstance.addTeam(3);
    fixture.detectChanges();
    el().querySelector('form')!.dispatchEvent(new Event('submit'));
    expect(store.change).toHaveBeenCalledWith('Best Duo', { name: 'Best Duo', winners: [{ userID: 9, teamID: null, value: '#1' }, { userID: null, teamID: 3, value: null }] }, jasmine.any(Function));
  });

  it('will not save an award with no winner', () => {
    text('Add an award').click();
    fixture.detectChanges();
    fixture.componentInstance.name.setValue('Rookie');
    fixture.detectChanges();
    expect(el().querySelector<HTMLButtonElement>('button[type=submit]')!.disabled).toBeTrue();
  });

  it('swaps two places of a list, and leaves it as it is for one outside it', () => {
    expect(swap([1, 2, 3], 0, 1)).toEqual([2, 1, 3]);
    expect(swap([1, 2, 3], 2, 3)).toEqual([1, 2, 3]);
    expect(swap([1, 2, 3], -1, 0)).toEqual([1, 2, 3]);
  });
});
