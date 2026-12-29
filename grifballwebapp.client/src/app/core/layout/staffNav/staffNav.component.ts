import { ChangeDetectionStrategy, Component, computed, input, signal } from '@angular/core';
import { RouterLink, RouterLinkActive } from '@angular/router';

/** The staff's two areas, apart: running the league, and running the site. A route's data says which its page is in. */
export type StaffArea = 'commissioner' | 'sysadmin';

interface StaffLink {
  title: string;
  path: string;
}

/** Each area's name and pages: the staff's own only, never a public page (it would leave the area). A season's are linked from the Commissioner Dashboard. */
const AREAS: Record<StaffArea, { title: string; links: readonly StaffLink[] }> = {
  commissioner: {
    title: 'Commissioner',
    links: [
      { title: 'Dashboard', path: '/commissioner-dashboard' },
      { title: 'Seasons', path: '/seasonManager' },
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

/** A staff area's menu: a column beside the page on a wide screen, a row of links above it on a narrower one, and a button that opens it on a phone. */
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
