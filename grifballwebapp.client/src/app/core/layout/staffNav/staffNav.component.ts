import { ChangeDetectionStrategy, Component, computed, input, signal } from '@angular/core';
import { RouterLink, RouterLinkActive } from '@angular/router';

/** The staff's two areas, apart: running the league, and running the site. A route's data says which its page is in. */
export type StaffArea = 'commissioner' | 'sysadmin';

interface StaffLink {
  title: string;
  path: string;
}

/** Each area's name and pages. A season's own pages (signups, draft, schedule) are linked from the Commissioner Dashboard. */
const AREAS: Record<StaffArea, { title: string; links: readonly StaffLink[] }> = {
  commissioner: {
    title: 'Commissioner',
    links: [
      { title: 'Dashboard', path: '/commissioner-dashboard' },
      { title: 'Seasons', path: '/seasonManager' },
      { title: 'Late League', path: '/late-league' },
      { title: 'Stat Flags', path: '/stat-flags' },
      { title: 'VOD Review', path: '/vod-review' },
      { title: 'Audit Log', path: '/audit-log' },
      { title: 'Excel Exporter', path: '/excel' },
    ],
  },
  sysadmin: {
    title: 'SysAdmin',
    links: [
      { title: 'Overview', path: '/sysadmin' },
      { title: 'User Management', path: '/usermanagement' },
      { title: 'Historical Import', path: '/sysadmin/historicalimport' },
      { title: 'Jobs', path: '/sysadmin/jobs' },
      { title: 'Court Models', path: '/court-models' },
      { title: 'Telemetry', path: '/sysadmin/telemetry' },
      { title: 'Infinite Client', path: '/infiniteclient' },
      { title: 'Database Backup', path: '/sysadmin/databasebackup' },
    ],
  },
};

/** A staff area's menu: a column beside the page, or on a narrow screen a button that opens it above. */
@Component({
  selector: 'app-staff-nav',
  imports: [RouterLink, RouterLinkActive],
  templateUrl: './staffNav.component.html',
  styleUrl: './staffNav.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class StaffNavComponent {
  readonly area = input.required<StaffArea>();
  readonly menu = computed(() => AREAS[this.area()]);
  /** Opened, where it is a button. */
  readonly open = signal(false);
}
