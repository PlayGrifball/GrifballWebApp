import { ChangeDetectionStrategy, Component, computed, effect, inject, input, linkedSignal, numberAttribute, signal, untracked, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatSelectModule } from '@angular/material/select';
import { RouterLink } from '@angular/router';
import { RichTextEditorComponent } from '@shared/richText/richTextEditor/richTextEditor.component';
import { SkeletonComponent } from '@shared/skeleton/skeleton.component';
import { SeasonRulesEditStore } from './seasonRulesEdit.store';

/** Writing a season's rules, with the blog's editor: saved as a draft, shown to everyone once published. Staff only. */
@Component({
  selector: 'app-season-rules-edit',
  imports: [FormsModule, MatButtonModule, MatFormFieldModule, MatSelectModule, RouterLink, RichTextEditorComponent, SkeletonComponent],
  templateUrl: './seasonRulesEdit.component.html',
  styleUrl: './seasonRulesEdit.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [SeasonRulesEditStore],
  // Closing or reloading the tab with unsaved writing asks first
  host: { '(window:beforeunload)': 'beforeUnload($event)' },
})
export class SeasonRulesEditComponent {
  private readonly store = inject(SeasonRulesEditStore);

  /** The :seasonID of the route. Angular keeps this page when only it changes, so a new one starts over on that season. */
  readonly seasonID = input.required({ transform: numberAttribute });

  readonly rules = this.store.rules;
  readonly seasonName = this.store.seasonName;
  readonly firstLoad = this.store.firstLoad;
  readonly failed = this.store.failed;
  readonly missing = this.store.missing;
  readonly busy = this.store.busy;
  readonly error = this.store.error;
  readonly otherSeasons = this.store.otherSeasons;
  /** Someone else changed the rules while this text was being written. */
  readonly changedUnderIt = this.store.changedUnderIt;
  /** The writer was signed out, or can't read the rules now: the text typed stays. */
  readonly unreadable = this.store.unreadable;
  readonly uploadImage = this.store.uploadImage;
  readonly isPublished = computed(() => this.rules()?.isPublished === true);

  private readonly editor = viewChild(RichTextEditorComponent);
  /** An image is on its way into the text: saving now would leave it out. */
  readonly uploading = computed(() => !!this.editor()?.uploading());

  /** The season whose rules are to be copied, picked in the list. */
  readonly copyFrom = signal<number | null>(null);
  /** The editor reads its text once, when it is made: a new number makes it again, from the text the server has. */
  readonly editorVersion = signal(0);
  /** The text the editor was made with: the typed text if there is some (the editor is never made again to show another than Save sends), else the server's as it was read. */
  readonly shown = linkedSignal({ source: this.editorVersion, computation: () => untracked(() => this.content ?? this.rules()?.content ?? '') });
  /** The editor's document, once it has changed it. */
  private content: string | null = null;
  private readonly changes = signal(0);
  private readonly saved = signal(0);
  readonly unsaved = computed(() => this.changes() !== this.saved());

  constructor() {
    this.store.seasonID.use(this.seasonID);
    // Another season (from one rules page to another) starts over
    let shown: number | null = null;
    effect(() => {
      const seasonID = this.seasonID();
      untracked(() => {
        if (shown !== null && shown !== seasonID)
          this.startOver();
        shown = seasonID;
      });
    });
  }

  private startOver(): void {
    this.content = null;
    this.changes.set(0);
    this.saved.set(0);
    this.copyFrom.set(null);
    this.editorVersion.update(n => n + 1);
  }

  contentChanged(content: string): void {
    this.content = content;
    this.changes.update(n => n + 1);
  }

  /** The text to save: the editor's, else what the editor was made with (the screen's, not what the server has by now). */
  private text(): string {
    return this.content ?? this.shown();
  }

  save(): void {
    const version = this.changes();
    this.store.save(this.text(), () => this.saved.set(version));
  }

  /** Saves the text and shows it to everyone. */
  publish(): void {
    const version = this.changes();
    this.store.saveAndPublish(this.text(), () => this.saved.set(version), () => undefined);
  }

  unpublish(): void {
    this.store.unpublish();
  }

  /** Takes the other season's rules in place of this one's text; the editor starts again from them. */
  copy(): void {
    const from = this.copyFrom();
    if (from === null || (this.hasText() && !window.confirm('Replace the rules written here with a copy of that season\'s? They become a draft again.')))
      return;
    this.store.copyFrom(from, () => {
      this.content = null;
      this.changes.set(0);
      this.saved.set(0);
      this.editorVersion.update(n => n + 1);
    });
  }

  private hasText(): boolean {
    return this.rules()?.content != null || this.unsaved();
  }

  /** Takes their version in place of the text written here. */
  useTheirs(): void {
    this.content = null;
    this.changes.set(0);
    this.saved.set(0);
    this.store.adopt();
    this.editorVersion.update(n => n + 1);
  }

  /** Keeps the text written here: the next save overwrites theirs. */
  keepMine(): void {
    // The text on the screen is the writer's now, typed or not: saved and published as it is, replacing theirs
    this.content ??= this.shown();
    this.changes.update(n => n + 1);
    this.store.adopt();
  }

  /** The route's guard: leaving with unsaved writing, or an image on its way, asks first. */
  canLeave(): boolean {
    return !(this.unsaved() || this.uploading()) || window.confirm('Leave without saving your changes?');
  }

  beforeUnload(event: BeforeUnloadEvent): void {
    if (this.unsaved() || this.uploading())
      event.preventDefault();
  }
}
