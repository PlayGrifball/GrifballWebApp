import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { UserManagementTabsComponent } from './userManagementTabs.component';

@Component({ template: '' })
class BlankPageComponent { }

describe('UserManagementTabsComponent', () => {
  it('links every user management page, and marks the one shown', async () => {
    TestBed.configureTestingModule({ providers: [provideRouter([{ path: '**', component: BlankPageComponent }])] });
    const fixture = TestBed.createComponent(UserManagementTabsComponent);
    const links = () => Array.from((fixture.nativeElement as HTMLElement).querySelectorAll('a'));
    const active = () => links().filter(a => a.getAttribute('aria-current') === 'page').map(a => a.textContent!.trim());

    for (const [url, title] of [['/usermanagement', 'Users'], ['/usermanagement/mergeuser/2/3', 'Merge Users'], ['/usermanagement/merges', 'Merges'], ['/usermanagement/claims', 'Gamertag Claims']]) {
      await TestBed.inject(Router).navigateByUrl(url);
      await fixture.whenStable();
      expect(active()).withContext(url).toEqual([title]);
    }
    expect(links().map(a => a.getAttribute('href'))).toEqual(['/usermanagement', '/usermanagement/createuser', '/usermanagement/mergeuser',
      '/usermanagement/merges', '/usermanagement/claims', '/usermanagement/pastgamertags']);
  });
});
