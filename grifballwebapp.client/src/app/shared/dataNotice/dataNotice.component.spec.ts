import { Component } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { BackfilledBannerComponent, DataNoticeComponent } from './dataNotice.component';

describe('DataNoticeComponent', () => {
  let fixture: ComponentFixture<DataNoticeComponent>;

  beforeEach(() => {
    fixture = TestBed.createComponent(DataNoticeComponent);
    fixture.componentRef.setInput('message', "Match schedule wasn't recorded for this season.");
  });

  const el = () => fixture.nativeElement as HTMLElement;

  it('says why the section is empty, as a note', () => {
    fixture.detectChanges();
    const note = el().querySelector('[role="note"]')!;
    expect(note.textContent).toContain("Match schedule wasn't recorded for this season.");
    expect(el().querySelector('a')).toBeNull();
  });

  it('links the source spreadsheet in a new tab when given', () => {
    fixture.componentRef.setInput('sourceUrl', 'https://docs.google.com/spreadsheets/d/x');
    fixture.detectChanges();
    const link = el().querySelector('a')!;
    expect(link.getAttribute('href')).toBe('https://docs.google.com/spreadsheets/d/x');
    expect(link.getAttribute('target')).toBe('_blank');
    expect(link.getAttribute('rel')).toContain('noopener');
    expect(link.textContent).toContain('Source spreadsheet');
  });
});

describe('BackfilledBannerComponent', () => {
  let fixture: ComponentFixture<BackfilledBannerComponent>;

  beforeEach(() => {
    fixture = TestBed.createComponent(BackfilledBannerComponent);
  });

  const el = () => fixture.nativeElement as HTMLElement;

  it('keeps what its page adds to it on its line', () => {
    @Component({ imports: [BackfilledBannerComponent], template: '<app-backfilled-banner><span class="extra">More</span></app-backfilled-banner>' })
    class HostComponent {}
    const host = TestBed.createComponent(HostComponent);
    host.detectChanges();

    expect((host.nativeElement as HTMLElement).querySelector('.backfilled .extra')?.textContent).toBe('More');
  });

  it('says the season was archived and links its spreadsheet', () => {
    fixture.componentRef.setInput('sourceUrl', 'https://docs.google.com/spreadsheets/d/y');
    fixture.componentRef.setInput('eraLabel', 'Founding Era (grifball.com)');
    fixture.detectChanges();
    expect(el().textContent).toContain('Archived from historical records');
    expect(el().textContent).toContain('Founding Era (grifball.com)');
    expect(el().querySelector('a')!.getAttribute('href')).toBe('https://docs.google.com/spreadsheets/d/y');
  });

  it('has no link without a spreadsheet', () => {
    fixture.detectChanges();
    expect(el().textContent).toContain('Archived from historical records');
    expect(el().querySelector('a')).toBeNull();
  });

  it('links every source spreadsheet by its label when a season has several', () => {
    fixture.componentRef.setInput('sourceUrl', 'https://docs.google.com/spreadsheets/d/a');
    fixture.componentRef.setInput('sources', [
      { url: 'https://docs.google.com/spreadsheets/d/a', label: 'Stats' },
      { url: 'https://docs.google.com/spreadsheets/d/b', label: 'Schedule' },
    ]);
    fixture.detectChanges();
    const links = Array.from(el().querySelectorAll('a'));
    expect(links.map(l => l.getAttribute('href'))).toEqual(['https://docs.google.com/spreadsheets/d/a', 'https://docs.google.com/spreadsheets/d/b']);
    expect(links.map(l => l.textContent!.trim())).toEqual(['Stats', 'Schedule']);
  });

  it('names a lone source by its own label when it is not the season\'s primary workbook', () => {
    fixture.componentRef.setInput('sourceUrl', 'https://docs.google.com/spreadsheets/d/a');
    fixture.componentRef.setInput('sources', [{ url: 'https://docs.google.com/spreadsheets/d/b', label: 'Schedule' }]);
    fixture.detectChanges();
    expect(el().querySelector('a')!.textContent).toContain('Schedule');
  });

  it('calls a lone source the source spreadsheet', () => {
    fixture.componentRef.setInput('sources', [{ url: 'https://docs.google.com/spreadsheets/d/a', label: 'Stats' }]);
    fixture.detectChanges();
    const links = el().querySelectorAll('a');
    expect(links).toHaveSize(1);
    expect(links[0].textContent).toContain('Source spreadsheet');
  });
});
