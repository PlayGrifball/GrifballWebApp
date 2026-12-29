import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { RouterLink, RouterLinkActive } from '@angular/router';
import { AccountService } from '../../auth/account.service';

interface StaffLink {
  title: string;
  path: string;
  /** A sysadmin's page: a commissioner isn't shown it. */
  sysadmin?: true;
}

/** The staff's pages, in the menu beside each of them. A season's own pages (signups, draft, schedule) are linked from the dashboard. */
const LINKS: readonly StaffLink[] = [
  { title: 'Dashboard', path: '/commissioner-dashboard' },
  { title: 'Seasons', path: '/seasonManager' },
  { title: 'Late League', path: '/late-league' },
  { title: 'Stat Flags', path: '/stat-flags' },
  { title: 'Audit Log', path: '/audit-log' },
  { title: 'Court Models', path: '/court-models' },
  { title: 'Excel Exporter', path: '/excel' },
  { title: 'User Management', path: '/usermanagement', sysadmin: true },
  { title: 'SysAdmin', path: '/sysadmin', sysadmin: true },
];

/** The staff area's menu: a column beside the page, or on a narrow screen a button that opens it above. */
@Component({
  selector: 'app-staff-nav',
  imports: [RouterLink, RouterLinkActive],
  templateUrl: './staffNav.component.html',
  styleUrl: './staffNav.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class StaffNavComponent {
  private readonly account = inject(AccountService);

  readonly links = computed(() => LINKS.filter(link => !link.sysadmin || this.account.isSysAdmin()));
  /** Opened, where it is a button. */
  readonly open = signal(false);
}
