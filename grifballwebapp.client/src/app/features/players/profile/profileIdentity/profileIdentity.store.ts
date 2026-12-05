import { HttpErrorResponse } from '@angular/common/http';
import { inject, Injectable, signal } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { MatSnackBar } from '@angular/material/snack-bar';
import type { SubmitGamertagClaimRequest, ClaimPreviewDto, ProfilePictureChoice } from '@api/models';
import { MyProfileService } from '@api/services/my-profile.service';
import { problemText } from '@shared/errorText';
import { resourceView } from '@shared/resourceView';
import { ProfilePictureRefresh } from '@shared/profilePicture/profilePictureRefresh.service';

/**
 * The signed-in user's identity settings: saving their region and the picture that shows for them, and their gamertag claims (looking a gamertag up,
 * claiming it, and the list of claims). One per panel (the component provides it).
 */
@Injectable()
export class ProfileIdentityStore {
  private readonly api = inject(MyProfileService);
  private readonly snackBar = inject(MatSnackBar);
  private readonly pictures = inject(ProfilePictureRefresh);

  private readonly _savingRegion = signal(false);
  readonly savingRegion = this._savingRegion.asReadonly();

  /** Saves the user's region (null: none); `saved` runs once it is. */
  setRegion(regionID: number | null, saved: () => void): void {
    this._savingRegion.set(true);
    this.api.setMyRegion({ body: { regionID } }).subscribe({
      next: () => {
        this._savingRegion.set(false);
        this.snackBar.open(regionID ? 'Region saved.' : 'Region cleared.', 'Close');
        saved();
      },
      error: (error: HttpErrorResponse) => {
        this._savingRegion.set(false);
        this.snackBar.open(problemText(error, "Couldn't save your region."), 'Close');
      },
    });
  }

  private readonly _savingPicture = signal(false);
  readonly savingPicture = this._savingPicture.asReadonly();

  /** Saves which of the user's Xbox images shows for them; `saved` runs once it is, `failed` when it is not. */
  setProfilePicture(userID: number | null, xboxUserID: number | null, profilePicture: ProfilePictureChoice, saved: () => void, failed: () => void = () => undefined): void {
    this._savingPicture.set(true);
    this.api.setMyProfilePicture({ body: { profilePicture } }).subscribe({
      next: () => {
        this._savingPicture.set(false);
        this.snackBar.open('Profile picture saved.', 'Close');
        if (userID !== null)
          void this.pictures.changed(userID, xboxUserID);
        saved();
      },
      error: (error: HttpErrorResponse) => {
        this._savingPicture.set(false);
        this.snackBar.open(problemText(error, "Couldn't save your profile picture."), 'Close');
        failed();
      },
    });
  }

  /** What the gamertag last looked up would claim; null before one is, and once it is claimed. */
  private readonly _preview = signal<ClaimPreviewDto | null>(null);
  readonly preview = this._preview.asReadonly();
  private readonly _previewing = signal(false);
  readonly previewing = this._previewing.asReadonly();
  private readonly _submitting = signal(false);
  readonly submitting = this._submitting.asReadonly();

  /** Looks a gamertag up: what claiming it would give, or why it can't be claimed. */
  previewClaim(gamertag: string): void {
    this._previewing.set(true);
    this.api.previewGamertagClaim({ gamertag }).subscribe({
      next: preview => {
        this._previewing.set(false);
        this._preview.set(preview);
      },
      error: (error: HttpErrorResponse) => {
        this._previewing.set(false);
        this.snackBar.open(problemText(error, "Couldn't look that gamertag up."), 'Close');
      },
    });
  }

  /** Claims a gamertag; `claimed` runs once the claim is sent (the preview is dropped and the claims load again). */
  claim(body: SubmitGamertagClaimRequest, claimed: () => void): void {
    this._submitting.set(true);
    this.api.claimGamertag({ body }).subscribe({
      next: claim => {
        this._submitting.set(false);
        this.snackBar.open(`Your claim to ${claim.gamertag} is waiting for a sysadmin.`, 'Close');
        this._preview.set(null);
        this.claims.reload();
        claimed();
      },
      error: (error: HttpErrorResponse) => {
        this._submitting.set(false);
        this.snackBar.open(problemText(error, "Couldn't send the claim."), 'Close');
      },
    });
  }

  private readonly claims = resourceView(rxResource({
    params: () => true,
    stream: () => this.api.getMyGamertagClaims(),
  }), []);
  readonly claimsLoaded = this.claims.hasValue;
  readonly claimRows = this.claims.value;
  readonly claimsFailed = this.claims.failed;
}
