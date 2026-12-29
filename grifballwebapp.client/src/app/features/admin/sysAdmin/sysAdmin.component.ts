import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { SysAdminStore } from './sysAdmin.store';

/** A page of the sysadmins' tools, linked from the SysAdmin page. */
export interface SysAdminTool {
  title: string;
  path: string;
  description: string;
}

const CLAIMS = '/usermanagement/claims';

/** The page's cards, in order. */
export const SYSADMIN_TOOLS: readonly SysAdminTool[] = [
  { title: 'User Management', path: '/usermanagement', description: 'Accounts and roles, past gamertags and merges.' },
  { title: 'Gamertag Claims', path: CLAIMS, description: 'Whose old gamertags are whose: approve or reject each claim.' },
  { title: 'Historical Import', path: '/sysadmin/historicalimport', description: 'Import past seasons from the historical archive.' },
  { title: 'Jobs', path: '/sysadmin/jobs', description: 'The recurring jobs: when they run, their state and their runs.' },
  { title: 'Court Models', path: '/court-models', description: "The replays' 3D courts: where each stands, and which is rendered next." },
  { title: 'Telemetry', path: '/sysadmin/telemetry', description: "The app's own logs, metrics and traces." },
  { title: 'Infinite Client', path: '/infiniteclient', description: "The Halo Infinite client's mode, status and sign-in." },
  { title: 'Database Backup', path: '/sysadmin/databasebackup', description: 'Download the database, or export it to another server.' },
];

/** Sysadmin: the site's users, and its own running (imports, jobs, telemetry, the Halo client, backups). */
@Component({
  selector: 'app-sys-admin',
  imports: [RouterLink],
  templateUrl: './sysAdmin.component.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [SysAdminStore],
})
export class SysAdminComponent {
  readonly claims = CLAIMS;
  readonly pendingClaims = inject(SysAdminStore).pendingClaims;

  readonly tools = SYSADMIN_TOOLS;
}
