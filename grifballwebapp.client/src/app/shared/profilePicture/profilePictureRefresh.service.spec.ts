import { TestBed } from '@angular/core/testing';
import { ProfilePictureRefresh } from './profilePictureRefresh.service';

describe('ProfilePictureRefresh', () => {
  let refresh: ProfilePictureRefresh;

  beforeEach(() => refresh = TestBed.inject(ProfilePictureRefresh));

  it('replaces the browser\'s copy of a changed picture, then gives that user alone a new address', async () => {
    const fetched = spyOn(window, 'fetch').and.resolveTo(new Response());
    expect(refresh.version('/api/users/7/profile-picture')).toBeNull();

    await refresh.changed(7);

    expect(fetched).toHaveBeenCalledOnceWith('/api/users/7/profile-picture', { cache: 'reload' });
    expect(refresh.version('/api/users/7/profile-picture')).not.toBeNull();
    expect(refresh.version('/api/users/8/profile-picture')).toBeNull();
  });

  it('replaces the copy asked for by their Xbox account too', async () => {
    const fetched = spyOn(window, 'fetch').and.resolveTo(new Response());

    await refresh.changed(7, 2533274791234);

    expect(fetched.calls.allArgs().map(args => args[0])).toEqual(['/api/users/7/profile-picture', '/api/xbox-accounts/2533274791234/profile-picture']);
    expect(refresh.version('/api/xbox-accounts/2533274791234/profile-picture')).not.toBeNull();
  });

  it('still asks again on screen when the copy cannot be replaced', async () => {
    spyOn(window, 'fetch').and.rejectWith(new TypeError('offline'));

    await refresh.changed(7);

    expect(refresh.version('/api/users/7/profile-picture')).not.toBeNull();
  });
});
