import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { MatSnackBar } from '@angular/material/snack-bar';
import { durationText, JobsComponent, splitInterval } from './jobs.component';
import { intervalText, JOBS_POLL_MS } from './jobs.store';
import type { JobDto, JobRunDto, JobsOverviewDto, JobStatusDto } from '@api/models';
import { chooseOption, optionLabels, selectedText } from '@shared/testing/matSelect';

function status(changes: Partial<JobStatusDto> = {}): JobStatusDto {
  return {
    lastResult: 'Succeeded', lastRunAt: '2026-10-31T06:00:00Z', lastDurationMs: 42, lastSucceededAt: '2026-10-31T06:00:00Z', lastFailedAt: null,
    lastFailureMessage: null, consecutiveFailures: 0, runCount: 6, failureCount: 0, ...changes,
  };
}

function job(name: string, changes: Partial<JobDto> = {}): JobDto {
  return {
    group: 'recurring', name, displayName: name, description: `What ${name} does`, recurring: true, enabled: true, state: 'Scheduled', intervalSeconds: 3600,
    defaultIntervalSeconds: 3600, nextRunAt: '2026-10-31T07:00:00Z', previousRunAt: '2026-10-31T06:00:00Z', pausedReason: null, pausedBy: null,
    pausedAt: null, running: [], status: status(), ...changes,
  };
}

const overview = (jobs: JobDto[]): JobsOverviewDto => ({
  jobs, nodes: [{ instanceID: 'worker-1', lastCheckInAt: '2026-10-31T06:59:58Z', state: 'Alive' }],
});

const run = (changes: Partial<JobRunDto> = {}): JobRunDto => ({
  firedAt: '2026-10-31T06:00:00Z', durationMs: 180, result: 'Succeeded', error: null, node: 'worker-1', manual: false, trigger: 'historical-refresh', ...changes,
});

describe('jobs page helpers', () => {
  it('words an interval', () => {
    expect([10, 300, 3600, 5400, 86400, 172800, 90061, null, 0].map(intervalText))
      .toEqual(['10 s', '5 min', '1 h', '1 h 30 min', '1 day', '2 days', '1 day 1 h 1 min 1 s', '-', '0 s']);
  });

  it('splits an interval into the largest whole unit', () => {
    expect([86400, 7200, 300, 90, 5].map(splitInterval)).toEqual([
      { value: 1, unit: 'days' }, { value: 2, unit: 'hours' }, { value: 5, unit: 'minutes' }, { value: 90, unit: 'seconds' }, { value: 5, unit: 'seconds' },
    ]);
  });

  it('words a duration', () => {
    expect([12.4, 3400, 125000].map(durationText)).toEqual(['12 ms', '3.4 s', '2 min 5 s']);
  });
});

describe('JobsComponent', () => {
  let fixture: ComponentFixture<JobsComponent>;
  let http: HttpTestingController;
  let snackBar: jasmine.SpyObj<MatSnackBar>;

  beforeEach(async () => {
    snackBar = jasmine.createSpyObj('MatSnackBar', ['open']);
    TestBed.configureTestingModule({
      providers: [provideHttpClient(withXhr()), provideHttpClientTesting(), provideRouter([]), { provide: MatSnackBar, useValue: snackBar }],
    });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(JobsComponent);
    fixture.detectChanges();
  });

  afterEach(() => {
    fixture.destroy();
    http.verify();
  });

  const el = () => fixture.nativeElement as HTMLElement;
  const text = (e: Element | null) => (e?.textContent ?? '').replace(/\s+/g, ' ').trim();
  const button = (label: string) =>
    Array.from(el().querySelectorAll<HTMLButtonElement>('button')).find(b => text(b) === label || b.getAttribute('aria-label') === label)!;
  const rows = () => Array.from(el().querySelectorAll('[aria-label="Jobs"] > table > tbody > tr:not(.jb-detail-row)'));

  /** After the last request is answered: the requests a change makes are checked straight after fixture.detectChanges() (a resource still loading keeps the fixture from being stable). */
  async function settle(): Promise<void> {
    await fixture.whenStable();
    fixture.detectChanges();
  }

  /** The jobs the list was last answered with: an action's reload answers the same. */
  let shown: JobDto[] = [];

  async function load(jobs: JobDto[]): Promise<void> {
    shown = jobs;
    fixture.detectChanges();
    http.expectOne('/api/jobs').flush(overview(jobs));
    await settle();
  }

  async function details(name: string, runs: JobRunDto[] = [run()]): Promise<void> {
    button(`Details of ${name}`).click();
    fixture.detectChanges();
    const history = http.expectOne(`/api/jobs/recurring/${name}/runs?take=50`);
    history.flush(runs);
    await settle();
  }

  /** The action's request, answered; then the list is read again. */
  async function answer(url: string, body: unknown): Promise<void> {
    fixture.detectChanges();
    const request = http.expectOne(url);
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual(body);
    request.flush(null, { status: 204, statusText: 'No Content' });
    fixture.detectChanges();
    http.expectOne('/api/jobs').flush(overview(shown));
    fixture.detectChanges();
  }

  it('lists the jobs: how often, their state, next and last run, and the scheduler', async () => {
    await load([
      job('historical-refresh', { intervalSeconds: 86400 }),
      job('xbox-placeholders', { state: 'Paused', pausedBy: 'Commander Grif', pausedReason: 'Paused on the Jobs page', nextRunAt: null }),
      job('matchmaking-queue', { intervalSeconds: 10, running: [{ fireInstanceID: 'f-1', startedAt: '2026-10-31T06:59:58Z', node: 'worker-1' }],
        status: status({ lastResult: 'Failed', failureCount: 3 }) }),
      job('season-events', { enabled: false, state: 'Off', intervalSeconds: null, nextRunAt: null, status: null }),
    ]);

    const cells = rows().map(r => Array.from(r.querySelectorAll('td')).map(text));
    expect(cells.map(c => c[0])).toEqual([
      'historical-refreshWhat historical-refresh does', 'xbox-placeholdersWhat xbox-placeholders does',
      'matchmaking-queueWhat matchmaking-queue does', 'season-eventsWhat season-events does',
    ]);
    expect(cells.map(c => c[1])).toEqual(['1 day', '1 h', '10 s', '-']);
    expect(cells.map(c => c[2])).toEqual(['Scheduled', 'Pausedby Commander Grif', 'ScheduledRunning', 'OffDiscord is off']);
    expect(cells[1][3]).toBe('-');
    expect(cells[2][5]).toBe('6 3 failed');
    expect(cells[3][4]).toBe('-');
    expect(text(el().querySelector('.jb-nodes'))).toContain('worker-1 (Alive');
    expect(button('Run now season-events').disabled).toBeTrue();
    expect(button('Pause season-events').disabled).toBeTrue();
    expect(button('Resume xbox-placeholders')).toBeTruthy();
  });

  it('shows a job’s runs and its schedule, filled in with its interval', async () => {
    await load([job('historical-refresh', { intervalSeconds: 86400, defaultIntervalSeconds: 86400 })]);
    await details('historical-refresh', [run(), run({ manual: true, result: 'Failed', error: 'The sheet went private' })]);

    const panel = el().querySelector('.jb-detail')!;
    const runRows = Array.from(panel.querySelectorAll('[aria-label="Recent runs"] tbody tr')).map(r => Array.from(r.querySelectorAll('td')).map(text));
    expect(runRows.map(r => [r[1], r[2], r[4]])).toEqual([['180 ms', 'Succeeded', 'Schedule'], ['180 ms', 'FailedThe sheet went private', 'Run now']]);
    expect((panel.querySelector<HTMLInputElement>('input[aria-label="Interval"]')!).value).toBe('1');
    const unitList = panel.querySelector('.jb-schedule mat-select')!;
    expect(await selectedText(fixture, unitList)).toBe('days');
    expect(unitList.closest('mat-form-field')!.querySelector('mat-label')!.textContent!.trim()).toBe('Unit');
    expect(optionLabels(fixture, unitList)).toEqual(['seconds', 'minutes', 'hours', 'days']);
    expect(button('Save').disabled).toBeTrue();
    expect(button('Reset to default (every 1 day)')).toBeTruthy();
  });

  it('opens a job’s details right under its row, and closes them with the same button', async () => {
    await load([job('historical-refresh'), job('xbox-placeholders')]);
    await details('historical-refresh');

    const detailRow = el().querySelector('.jb-detail-row')!;
    expect(detailRow.previousElementSibling).toBe(rows()[0]);
    expect(rows()[1].querySelector('.jb-strong')!.textContent).toContain('xbox-placeholders');

    button('Details of historical-refresh').click();
    fixture.detectChanges();
    expect(el().querySelector('.jb-detail')).toBeNull();
  });

  it('runs a job now, pauses and resumes it', async () => {
    await load([job('historical-refresh'), job('xbox-placeholders', { state: 'Paused' })]);

    button('Run now historical-refresh').click();
    await answer('/api/jobs/recurring/historical-refresh/run', null);
    expect(snackBar.open).toHaveBeenCalledWith('historical-refresh will run in a few seconds.', 'Close', { duration: 4000 });
    await settle();

    button('Pause historical-refresh').click();
    await answer('/api/jobs/recurring/historical-refresh/paused', { paused: true });
    expect(snackBar.open).toHaveBeenCalledWith('historical-refresh is paused.', 'Close', { duration: 4000 });
  });

  it('shows a manual-only job run by hand: no interval, no pause and no schedule, but Run now', async () => {
    await load([job('xbox-placeholder-cleanup', { state: 'Manual', intervalSeconds: null, defaultIntervalSeconds: null, nextRunAt: null })]);

    const cells = Array.from(rows()[0].querySelectorAll('td')).map(text);
    expect(cells[1]).toBe('-');
    expect(cells[2]).toBe('Run by hand');
    expect(button('Pause xbox-placeholder-cleanup').disabled).toBeTrue();
    expect(button('Run now xbox-placeholder-cleanup').disabled).toBeFalse();

    await details('xbox-placeholder-cleanup');
    expect(el().querySelector('.jb-detail .jb-schedule')).toBeNull();
  });

  it('resumes a paused job', async () => {
    await load([job('xbox-placeholders', { state: 'Paused' })]);
    button('Resume xbox-placeholders').click();
    await answer('/api/jobs/recurring/xbox-placeholders/paused', { paused: false });
    expect(snackBar.open).toHaveBeenCalledWith('xbox-placeholders is resumed.', 'Close', { duration: 4000 });
  });

  it('spans every column of the table with the details row', async () => {
    await load([job('historical-refresh')]);
    await details('historical-refresh');

    const columns = el().querySelectorAll('[aria-label="Jobs"] > table > thead th').length;
    expect(columns).toBe(7);
    expect(el().querySelector('.jb-detail-row > td')!.getAttribute('colspan')).toBe(String(columns));
  });

  it('keeps an unsaved interval as typed while another job’s details are open, and drops it once set back', async () => {
    await load([job('historical-refresh', { intervalSeconds: 86400 }), job('xbox-placeholders', { intervalSeconds: 600 })]);
    await details('historical-refresh');
    const interval = () => el().querySelector<HTMLInputElement>('input[aria-label="Interval"]')!;
    const unit = () => el().querySelector('.jb-schedule mat-select')!;
    const typed = async () => [interval().value, await selectedText(fixture, unit())];
    interval().value = '120';
    interval().dispatchEvent(new Event('input'));
    chooseOption(fixture, unit(), 'minutes');
    await settle();

    await details('xbox-placeholders');
    expect(await typed()).toEqual(['10', 'minutes']);

    await details('historical-refresh');
    expect(await typed()).toEqual(['120', 'minutes']);

    // Set back to its schedule, the edit isn't kept
    interval().value = '1';
    interval().dispatchEvent(new Event('input'));
    chooseOption(fixture, unit(), 'days');
    await settle();
    await details('xbox-placeholders');
    await details('historical-refresh');
    expect(await typed()).toEqual(['1', 'days']);
  });

  it('keeps no draft of an interval left untouched: a schedule changed meanwhile shows when the job opens again', async () => {
    await load([job('historical-refresh', { intervalSeconds: 86400 }), job('xbox-placeholders', { intervalSeconds: 600 })]);
    await details('historical-refresh');
    await details('xbox-placeholders');

    // Changed elsewhere: the list read again after an action answers with it
    shown = [job('historical-refresh', { intervalSeconds: 21600 }), job('xbox-placeholders', { intervalSeconds: 600 })];
    button('Run now xbox-placeholders').click();
    await answer('/api/jobs/recurring/xbox-placeholders/run', null);
    http.expectOne(r => r.url.endsWith('/runs')).flush([run()]);
    await settle();

    await details('historical-refresh');
    expect(el().querySelector<HTMLInputElement>('input[aria-label="Interval"]')!.value).toBe('6');
    expect(await selectedText(fixture, el().querySelector('.jb-schedule mat-select')!)).toBe('hours');
  });

  it('changes how often a job runs, and resets it', async () => {
    await load([job('historical-refresh', { intervalSeconds: 86400, defaultIntervalSeconds: 86400 })]);
    await details('historical-refresh');

    const input = el().querySelector<HTMLInputElement>('input[aria-label="Interval"]')!;
    input.value = '12';
    input.dispatchEvent(new Event('input'));
    chooseOption(fixture, el().querySelector('.jb-schedule mat-select')!, 'hours');
    await settle();
    button('Save').click();
    await answer('/api/jobs/recurring/historical-refresh/interval', { intervalSeconds: 43200 });
    expect(snackBar.open).toHaveBeenCalledWith('historical-refresh runs every 12 h.', 'Close', { duration: 4000 });
    // The runs are read again with the list
    http.expectOne(r => r.url.endsWith('/runs')).flush([run()]);
    await settle();

    button('Reset to default (every 1 day)').click();
    await answer('/api/jobs/recurring/historical-refresh/schedule/reset', null);
    http.expectOne(r => r.url.endsWith('/runs')).flush([run()]);
    await settle();
    expect(el().querySelector<HTMLInputElement>('input[aria-label="Interval"]')!.value).toBe('1');
  });

  it('fills in the default after a reset only if that job is still open', async () => {
    await load([job('historical-refresh', { intervalSeconds: 600, defaultIntervalSeconds: 86400 }), job('xbox-placeholders', { intervalSeconds: 600 })]);
    await details('historical-refresh');
    button('Reset to default (every 1 day)').click();
    fixture.detectChanges();
    const reset = http.expectOne('/api/jobs/recurring/historical-refresh/schedule/reset');

    // Another job opened before the reset answered
    await details('xbox-placeholders');
    reset.flush(null, { status: 204, statusText: 'No Content' });
    fixture.detectChanges();
    http.expectOne('/api/jobs').flush(overview(shown));
    http.expectOne(r => r.url.endsWith('/runs')).flush([run()]);
    await settle();

    expect(el().querySelector<HTMLInputElement>('input[aria-label="Interval"]')!.value).toBe('10');
    expect(await selectedText(fixture, el().querySelector('.jb-schedule mat-select')!)).toBe('minutes');
  });

  it('resets a job without a default to a minute', async () => {
    await load([job('historical-refresh', { intervalSeconds: 600, defaultIntervalSeconds: null })]);
    await details('historical-refresh');

    // The schedule's last button, Reset to default
    el().querySelector<HTMLButtonElement>('.jb-schedule button:last-of-type')!.click();
    await answer('/api/jobs/recurring/historical-refresh/schedule/reset', null);
    http.expectOne(r => r.url.endsWith('/runs')).flush([run()]);
    await settle();

    expect(el().querySelector<HTMLInputElement>('input[aria-label="Interval"]')!.value).toBe('1');
    expect(await selectedText(fixture, el().querySelector('.jb-schedule mat-select')!)).toBe('minutes');
  });

  it('refuses an interval under 5 seconds', async () => {
    await load([job('historical-refresh')]);
    await details('historical-refresh');
    chooseOption(fixture, el().querySelector('.jb-schedule mat-select')!, 'seconds');
    const input = el().querySelector<HTMLInputElement>('input[aria-label="Interval"]')!;
    input.value = '2';
    input.dispatchEvent(new Event('input'));
    await settle();
    expect(button('Save').disabled).toBeTrue();
  });

  it('stops a running job', async () => {
    await load([job('matchmaking-queue', { running: [{ fireInstanceID: 'f-1', startedAt: '2026-10-31T06:59:58Z', node: 'worker-1' }] })]);
    await details('matchmaking-queue');
    button('Stop').click();
    await answer('/api/job-runs/f-1/interrupt', null);
    http.expectOne(r => r.url.endsWith('/runs')).flush([]);
    await settle();
    expect(text(el().querySelector('.jb-detail'))).toContain('No runs in the last week.');
  });

  it('says why an action failed', async () => {
    await load([job('historical-refresh')]);
    button('Run now historical-refresh').click();
    fixture.detectChanges();
    http.expectOne(r => r.url.endsWith('/run')).flush({ title: 'Conflict', detail: 'The job is off' }, { status: 409, statusText: 'Conflict' });
    await settle();
    expect(snackBar.open).toHaveBeenCalledWith(jasmine.any(String), 'Close');
    expect(button('Run now historical-refresh').disabled).toBeFalse();
  });

  it('says when the jobs couldn’t be loaded, and when there are none', async () => {
    fixture.detectChanges();
    http.expectOne('/api/jobs').flush(null, { status: 500, statusText: 'Server Error' });
    await settle();
    expect(text(el().querySelector('[role=alert]'))).toBe("The jobs couldn't be loaded.");
  });

  it('reads the jobs again a poll after a failed read', async () => {
    jasmine.clock().install();
    try {
      fixture.detectChanges();
      http.expectOne('/api/jobs').flush(null, { status: 500, statusText: 'Server Error' });
      await Promise.resolve();
      fixture.detectChanges();
      expect(text(el().querySelector('[role=alert]'))).toBe("The jobs couldn't be loaded.");

      jasmine.clock().tick(JOBS_POLL_MS - 1);
      http.expectNone('/api/jobs');
      jasmine.clock().tick(1);
      fixture.detectChanges();
      // While it reads again: still the error, not a skeleton flashing in its place
      expect(text(el().querySelector('[role=alert]'))).toBe("The jobs couldn't be loaded.");
      expect(el().querySelector('app-skeleton')).toBeNull();
      http.expectOne('/api/jobs').flush(overview([job('historical-refresh')]));
      await Promise.resolve();
      fixture.detectChanges();
      expect(rows()).toHaveSize(1);
      expect(el().querySelector('[role=alert]')).toBeNull();
    } finally {
      jasmine.clock().uninstall();
    }
  });

  it('marks only a failed run as a failure, and calls an on-demand job by its own name', async () => {
    await load([
      job('active-season-pulls', { status: status({ lastResult: 'Skipped' }) }),
      job('xbox-placeholders', { status: status({ lastResult: 'Failed' }) }),
      job('SeasonMatchPullJob', { group: 'QRTZ_SCHEDULED', displayName: 'season-match-pull', state: 'OnDemand', recurring: false, intervalSeconds: null, nextRunAt: null, status: null }),
    ]);

    const result = (row: number) => rows()[row].querySelectorAll('td')[4].querySelector('span')!;
    expect(result(0).classList).not.toContain('jb-failed');
    expect(result(1).classList).toContain('jb-failed');
    expect(text(rows()[2].querySelector('.jb-strong'))).toBe('season-match-pull');
    expect(button('Run now season-match-pull').disabled).toBeTrue();
    expect(button('Pause season-match-pull').disabled).toBeTrue();
  });

  it('says there are no jobs before a worker has started', async () => {
    await load([]);
    expect(text(rows()[0])).toBe('No jobs yet: the worker makes them as it starts.');
    expect(el().querySelector('.jb-detail')).toBeNull();
  });
});
