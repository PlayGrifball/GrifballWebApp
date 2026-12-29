import { ChangeDetectionStrategy, Component } from '@angular/core';
import { RouterLink, RouterLinkActive } from '@angular/router';

/** The user management pages, on each of them: from any one to any other, and back to the users. */
@Component({
  selector: 'app-user-management-tabs',
  imports: [RouterLink, RouterLinkActive],
  template: `
    <nav class="hud-tabs" aria-label="User management">
      @for (tab of tabs; track tab.path) {
        <a class="hud-tab" [routerLink]="tab.path" routerLinkActive="hud-tab--active" ariaCurrentWhenActive="page"
           [routerLinkActiveOptions]="{ exact: tab.path === '/usermanagement' }">{{tab.title}}</a>
      }
    </nav>
  `,
  styles: `:host { display: block; }`,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class UserManagementTabsComponent {
  readonly tabs = [
    { title: 'Users', path: '/usermanagement' },
    { title: 'Create New User', path: '/usermanagement/createuser' },
    { title: 'Merge Users', path: '/usermanagement/mergeuser' },
    { title: 'Merges', path: '/usermanagement/merges' },
    { title: 'Gamertag Claims', path: '/usermanagement/claims' },
    { title: 'Past Gamertags', path: '/usermanagement/pastgamertags' },
  ];
}
