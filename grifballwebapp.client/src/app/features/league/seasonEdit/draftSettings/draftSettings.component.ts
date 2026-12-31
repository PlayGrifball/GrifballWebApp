import { ChangeDetectionStrategy, Component, computed, inject, input, linkedSignal, signal } from '@angular/core';
import { ControlContainer, FormsModule, NgForm } from '@angular/forms';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatSelectModule } from '@angular/material/select';
import type { DraftSettingsDto } from '@api/models';
import { DraftSettingsStore } from './draftSettings.store';

/** A new season's draft: in turns, and the rules a bid draft of it starts with (the server's defaults). */
const newDraft = (): DraftSettingsDto => ({ draftType: 'Snake', budget: 600, teamSize: 4, minimumBid: 10, minimumRaise: 10, bidSeconds: 300 });

/** The season editor's draft section: in turns or by bids, and a bid draft's rules. Saved with the season ({@link save}). */
@Component({
  selector: 'app-draft-settings',
  imports: [FormsModule, MatFormFieldModule, MatInputModule, MatSelectModule],
  templateUrl: './draftSettings.component.html',
  styles: ':host { display: contents; } .hud-field-grid { align-items: start; }',
  providers: [DraftSettingsStore],
  // Its fields are the season form's
  viewProviders: [{ provide: ControlContainer, useExisting: NgForm }],
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class DraftSettingsComponent {
  private readonly store = inject(DraftSettingsStore);

  /** The season edited (0: a new one). */
  readonly seasonID = input.required<number>();

  /** The season's settings couldn't be loaded: nothing to show or save in their place. */
  readonly failed = this.store.failed;

  readonly model = linkedSignal(() => this.store.settings() ?? newDraft());
  private readonly changed = signal(false);

  constructor() {
    this.store.seasonID.use(this.seasonID);
  }

  patch(changes: Partial<DraftSettingsDto>): void {
    this.changed.set(true);
    this.model.update(model => ({ ...model, ...changes }));
  }

  /** How long a bid stands, in minutes; none typed: null. */
  readonly bidMinutes = computed(() => this.model().bidSeconds / 60 || null);

  setBidMinutes(minutes: number | null): void {
    this.patch({ bidSeconds: Math.round((minutes ?? 0) * 60) });
  }

  /** Saves the settings of the season just saved, when any was changed; never over ones that aren't in (or couldn't be loaded). */
  save(seasonID: number): void {
    if (this.changed() && (this.seasonID() === 0 || this.store.settings()))
      this.store.save(seasonID, this.model(), () => this.changed.set(false));
  }
}
