import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import type { CommissionerDashboardDto } from '@api/models';
import { CommissionerDashboardStore } from './commissionerDashboard.store';

const data = { pendingReschedules: [] } as unknown as CommissionerDashboardDto;

describe('CommissionerDashboardStore', () => {
  let store: CommissionerDashboardStore;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [CommissionerDashboardStore, provideHttpClient(withXhr()), provideHttpClientTesting()] });
    store = TestBed.inject(CommissionerDashboardStore);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('loads the dashboard, and says when it fails, clearing that on a retry', () => {
    spyOn(console, 'error');
    expect(store.loading()).toBeTrue();
    store.load();
    http.expectOne('/api/commissioner-dashboard').flush('x', { status: 500, statusText: 'Server Error' });
    expect(store.loading()).toBeFalse();
    expect(store.error()).toBe('Failed to load dashboard data');

    store.load();
    expect(store.loading()).toBeTrue();
    expect(store.error()).toBeNull();
    http.expectOne('/api/commissioner-dashboard').flush(data);
    expect(store.loading()).toBeFalse();
    expect(store.dashboardData()).toEqual(data);
  });

  it('clears the season shown for another, and keeps it when asked for itself', () => {
    const shown = { season: { seasonID: 1 } } as unknown as CommissionerDashboardDto;
    store.show(undefined);
    http.expectOne('/api/commissioner-dashboard').flush(shown);

    store.show(1);
    expect(store.loading()).toBeFalse();
    expect(store.dashboardData()).toEqual(shown);
    http.expectOne('/api/commissioner-dashboard?seasonID=1').flush(shown);

    store.show(2);
    expect(store.loading()).toBeTrue();
    expect(store.dashboardData()).toBeNull();
    http.expectOne('/api/commissioner-dashboard?seasonID=2').flush(data);
  });

  it('drops the answer of a season no longer asked for', () => {
    store.show(1);
    const first = http.expectOne('/api/commissioner-dashboard?seasonID=1');
    store.show(2);
    expect(first.cancelled).toBeTrue();
    http.expectOne('/api/commissioner-dashboard?seasonID=2').flush(data);
    expect(store.dashboardData()).toEqual(data);
  });

  it("makes a request's Discord thread, then loads the dashboard again, whatever the answer", () => {
    spyOn(console, 'error');
    store.createDiscordThread(7);
    http.expectOne({ method: 'POST', url: '/api/reschedules/7/discord-thread' }).flush({});
    http.expectOne('/api/commissioner-dashboard').flush(data);

    store.createDiscordThread(7);
    http.expectOne('/api/reschedules/7/discord-thread').flush('x', { status: 500, statusText: 'Server Error' });
    http.expectOne('/api/commissioner-dashboard').flush(data);
    expect(console.error).toHaveBeenCalled();
  });
});
